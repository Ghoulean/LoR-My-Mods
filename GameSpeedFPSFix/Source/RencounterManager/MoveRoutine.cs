using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// The time source used by the patched movement code: a substep's share of the frame while
    /// <see cref="SubstepRoutine"/> is running a substep, and Time.deltaTime otherwise.
    /// </summary>
    internal static class MoveClock
    {
        private static bool _active;
        private static float _deltaTime;

        private static readonly MethodInfo GetDeltaTime = AccessTools.PropertyGetter(typeof(Time), nameof(Time.deltaTime));
        private static readonly MethodInfo UnitySmoothDamp = AccessTools.Method(typeof(Vector3), nameof(Vector3.SmoothDamp),
            new[] { typeof(Vector3), typeof(Vector3), typeof(Vector3).MakeByRefType(), typeof(float) });
        private static readonly MethodInfo ClockDeltaTime = AccessTools.PropertyGetter(typeof(MoveClock), nameof(DeltaTime));
        private static readonly MethodInfo ClockSmoothDamp = AccessTools.Method(typeof(MoveClock), nameof(SmoothDamp));

        public static float DeltaTime
        {
            get
            {
                return _active ? _deltaTime : Time.deltaTime;
            }
        }

        public static void Begin(float deltaTime)
        {
            _active = true;
            _deltaTime = deltaTime;
        }

        public static void End()
        {
            _active = false;
        }

        /// <summary>Replaces Vector3.SmoothDamp(current, target, ref velocity, smoothTime), which reads Time.deltaTime internally.</summary>
        public static Vector3 SmoothDamp(Vector3 current, Vector3 target, ref Vector3 velocity, float smoothTime)
        {
            return Vector3.SmoothDamp(current, target, ref velocity, smoothTime, Mathf.Infinity, DeltaTime);
        }

        /// <summary>
        /// Transpiler body: points a method's Time.deltaTime reads and 4-argument Vector3.SmoothDamp calls
        /// at this clock. Used for MoveRoutine and for code it calls during a substep.
        /// </summary>
        public static IEnumerable<CodeInstruction> Redirect(IEnumerable<CodeInstruction> instructions, MethodBase method)
        {
            List<CodeInstruction> codes = instructions.ToList();
            int replaced = 0;
            foreach (CodeInstruction ci in codes)
            {
                if ((ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) || !(ci.operand is MethodInfo target))
                {
                    continue;
                }
                MethodInfo hook = target == GetDeltaTime ? ClockDeltaTime : target == UnitySmoothDamp ? ClockSmoothDamp : null;
                if (hook == null)
                {
                    continue;
                }
                ci.opcode = OpCodes.Call;
                ci.operand = hook;
                replaced++;
            }
            Log.Info("MoveClock: " + replaced + " time reads redirected in " + method.DeclaringType.Name + "." + method.Name + ".");
            return codes;
        }
    }

    /// <summary>
    /// Runs RencounterManager.MoveRoutine (the attack/knockback choreography after each die, e.g. every hit of
    /// Furioso) in 60 Hz substeps.
    ///
    /// MoveRoutine yields WaitForEndOfFrame once per tick. Every MovingAction costs at least one tick in its
    /// move loop plus one tick after it, and its delay is only checked once per tick, so the overshoot is lost.
    /// At 15 fps a 0.01 s action takes 0.13 s instead of 0.03 s, and a multi-action routine like Furioso
    /// adds that up for every hit. Calling MoveNext several times per frame, each with an equal share of the
    /// frame's delta time, makes the routine behave as it does at 60 fps.
    /// </summary>
    internal sealed class SubstepRoutine : IEnumerator
    {
        private const float StepTime = 1f / 60f;
        private const int MaxSubsteps = 8;

        private readonly IEnumerator _inner;
        private readonly Stopwatch _wall = Stopwatch.StartNew();
        private bool _started;
        private int _frames;
        private int _ticks;

        public SubstepRoutine(IEnumerator inner)
        {
            _inner = inner;
        }

        public object Current
        {
            get
            {
                return _inner.Current;
            }
        }

        public bool MoveNext()
        {
            if (!_started)
            {
                // The synchronous first call from StartCoroutine: run up to the first yield, as vanilla does.
                _started = true;
                Log.Info("MoveRoutine start.");
                return Step(Time.deltaTime);
            }

            float deltaTime = Time.deltaTime;
            int substeps = Mathf.Clamp(Mathf.CeilToInt(deltaTime / StepTime - 0.01f), 1, MaxSubsteps);
            float subDelta = deltaTime / substeps;
            _frames++;
            for (int i = 0; i < substeps; i++)
            {
                if (!Step(subDelta))
                {
                    Log.Info("MoveRoutine end. real=" + (_wall.Elapsed.TotalMilliseconds / 1000.0).ToString("F4")
                        + "s frames=" + _frames + " ticks=" + _ticks);
                    return false;
                }
                if (!(_inner.Current is WaitForEndOfFrame))
                {
                    // Only the pause loop yields anything else (null); let real frames pass.
                    break;
                }
            }
            return true;
        }

        public void Reset()
        {
            _inner.Reset();
        }

        private bool Step(float deltaTime)
        {
            _ticks++;
            MoveClock.Begin(deltaTime);
            try
            {
                return _inner.MoveNext();
            }
            finally
            {
                MoveClock.End();
            }
        }
    }

    /// <summary>Wraps the MoveRoutine enumerator at its one call site, right before StartCoroutine gets it.</summary>
    [HarmonyPatch(typeof(RencounterManager), "SetMovingStateByActionResult")]
    internal static class WrapMoveRoutine
    {
        private static readonly MethodInfo MoveRoutine = AccessTools.Method(typeof(RencounterManager), "MoveRoutine");
        private static readonly MethodInfo Wrap = AccessTools.Method(typeof(WrapMoveRoutine), nameof(WrapEnumerator));

        public static IEnumerator WrapEnumerator(IEnumerator inner)
        {
            return new SubstepRoutine(inner);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            int wrapped = 0;
            foreach (CodeInstruction ci in instructions)
            {
                yield return ci;
                if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && ci.operand is MethodInfo m && m == MoveRoutine)
                {
                    yield return new CodeInstruction(OpCodes.Call, Wrap);
                    wrapped++;
                }
            }
            if (wrapped == 0)
            {
                Log.Info("No MoveRoutine call found in SetMovingStateByActionResult (game update?).");
            }
        }
    }

    /// <summary>
    /// Points the movement code's time reads at <see cref="MoveClock"/>: MoveRoutine's body (the iterator's
    /// MoveNext) and the helpers it calls each tick. Custom moves that read Time.deltaTime themselves instead
    /// of using their argument have their own patch files (see <c>RolandArgaliaFinalFight.cs</c>).
    /// </summary>
    [HarmonyPatch]
    internal static class UseMoveClock
    {
        private static readonly MethodSite[] Helpers =
        {
            new MethodSite(typeof(RencounterManager), "MoveForward"),
            new MethodSite(typeof(RencounterManager), "MoveBack"),
            new MethodSite(typeof(RencounterManager), "MoveToOponnent"),
            new MethodSite(typeof(RencounterManager), "MoveToOponnent_Near"),
            new MethodSite(typeof(RencounterManager), "MoveToOponnent_Near2"),
            new MethodSite(typeof(RencounterManager), "Confrontation"),
            new MethodSite(typeof(RencounterManager), "Competition"),
        };

        private static IEnumerable<MethodBase> TargetMethods()
        {
            MethodInfo moveRoutine = AccessTools.Method(typeof(RencounterManager), "MoveRoutine");
            MethodInfo moveNext = moveRoutine == null ? null : AccessTools.EnumeratorMoveNext(moveRoutine);
            if (moveNext == null)
            {
                Log.Info("MoveRoutine iterator not found; skipping.");
            }
            else
            {
                yield return moveNext;
            }
            foreach (MethodInfo m in MethodSite.Resolve(Helpers))
            {
                yield return m;
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return MoveClock.Redirect(instructions, __originalMethod);
        }
    }
}

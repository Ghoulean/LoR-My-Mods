using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Rewrites the calls to RencounterStateTimer.Start/Reset/Tick inside RencounterManager's state machine so
    /// that they go through <see cref="StateClock"/>.
    ///
    /// The calls are rewritten at the call sites (a transpiler) instead of patching the timer methods
    /// themselves. Those methods are a few bytes of IL each, and Mono's JIT may inline them into callers,
    /// which would silently bypass a Harmony patch. Rewriting the call sites only affects the state machine.
    /// StartRencounter, EndRencounter and EndRencounterForcely keep their vanilla Reset() calls.
    /// </summary>
    [HarmonyPatch]
    internal static class RedirectTimerCalls
    {
        private static readonly string[] StateMachineMethods =
        {
            "Update",
            "EnableUI",
            "MoveDice",
            "PrintEnemyVanillaDice",
            "PrintEnemyResultDice",
            "WaitLibrarian",
            "PrintLibrarianVanillaDice",
            "PrintLibrarianResultDice",
            "PrintActivatedAbility",
            "MoveUnits",
        };

        private static readonly MethodInfo TimerStart = AccessTools.Method(typeof(RencounterStateTimer), nameof(RencounterStateTimer.Start));
        private static readonly MethodInfo TimerReset = AccessTools.Method(typeof(RencounterStateTimer), nameof(RencounterStateTimer.Reset));
        private static readonly MethodInfo TimerTick = AccessTools.Method(typeof(RencounterStateTimer), nameof(RencounterStateTimer.Tick));

        private static readonly MethodInfo HookStart = AccessTools.Method(typeof(StateClock), nameof(StateClock.Start));
        private static readonly MethodInfo HookReset = AccessTools.Method(typeof(StateClock), nameof(StateClock.Reset));
        private static readonly MethodInfo HookTick = AccessTools.Method(typeof(StateClock), nameof(StateClock.EndOfFrameTick));

        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string name in StateMachineMethods)
            {
                MethodInfo m = AccessTools.Method(typeof(RencounterManager), name);
                if (m == null)
                {
                    Debug.LogWarning("[GameSpeedFpsFix] RencounterManager." + name + " not found; skipping.");
                }
                else
                {
                    yield return m;
                }
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            List<CodeInstruction> codes = instructions.ToList();
            int replaced = 0;

            foreach (CodeInstruction ci in codes)
            {
                if ((ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) || !(ci.operand is MethodInfo target))
                {
                    continue;
                }

                MethodInfo hook =
                    target == TimerStart ? HookStart :
                    target == TimerReset ? HookReset :
                    target == TimerTick ? HookTick :
                    null;
                if (hook == null)
                {
                    continue;
                }

                // Instance method (this, args...) -> static method (RencounterStateTimer, args...): same stack shape.
                ci.opcode = OpCodes.Call;
                ci.operand = hook;
                replaced++;
            }

            if (replaced == 0)
            {
                Debug.LogWarning("[GameSpeedFpsFix] No timer calls found in RencounterManager." + __originalMethod.Name + " (game update?).");
            }

            return codes;
        }
    }

    /// <summary>Drop any leftover carry at the edges of a clash so it cannot leak into the next one.</summary>
    [HarmonyPatch(typeof(RencounterManager))]
    internal static class ClearClockOnRencounterBoundaries
    {
        [HarmonyPatch(nameof(RencounterManager.StartRencounter))]
        [HarmonyPostfix]
        private static void AfterStart()
        {
            StateClock.Clear();
            Log.ClashStart();
        }

        [HarmonyPatch(nameof(RencounterManager.EndRencounterForcely))]
        [HarmonyPostfix]
        private static void AfterEndForcely()
        {
            StateClock.Clear();
            Log.ClashEnd("forced");
        }

        [HarmonyPatch(nameof(RencounterManager.EndRencounter))]
        [HarmonyPostfix]
        private static void AfterEnd()
        {
            Log.ClashEnd("normal");
        }
    }
}

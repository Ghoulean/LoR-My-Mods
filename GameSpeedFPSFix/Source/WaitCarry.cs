using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UI;
using UnityEngine;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Coroutines that step through a loop with <c>yield return new WaitForSeconds(s)</c>: per-item reveal
    /// staggers, typewriter text, fixed-timestep fades and tick-driven jitter.
    ///
    /// Unity resumes a WaitForSeconds on the first frame at or after its deadline, and the next wait is
    /// measured from that frame. Each step therefore takes max(s, one frame) plus the overshoot, and the
    /// loop can never run faster than one step per frame. <c>UIItemSlot.Coroutine_FadeOut</c>, for example,
    /// fades in 0.02 s steps, so at 15 fps its fade takes 3.3 times its effectTime.
    ///
    /// <see cref="Run"/> drives such a coroutine on a virtual schedule instead: a wait that directly follows
    /// another wait starts at the previous wait's deadline rather than at the current frame, and when
    /// several deadlines have already passed, the steps run back to back in the same frame. Any other
    /// yield (null, a frame, a nested coroutine...) is passed through to Unity and ends the chain.
    /// </summary>
    internal static class WaitCarry
    {
        /// <summary>
        /// UI routines, patched centrally by <see cref="CarryUiRoutineWaits"/>. Battle routines have their own
        /// patch files, which call <see cref="PatchTargets"/> and <see cref="WrapRoutines"/>.
        /// Every routine listed must have its loop paced only by WaitForSeconds (no per-frame delta reads).
        /// </summary>
        public static readonly MethodSite[] Routines =
        {
            new MethodSite(typeof(UIItemSlot), "Coroutine_FadeOut"),
            new MethodSite(typeof(UIMainPanel), "ZoomInEffect"),
            new MethodSite(typeof(UIBattleResultFloorSlot), "RevealSlotProcess"),
            new MethodSite(typeof(UIBattleResultEnemySlotList), "RevealEnemyListRoutine"),
            new MethodSite(typeof(UIBattleResultSephirahListPanel), "RevealFloorRoutine"),
            new MethodSite(typeof(UIBattleSettingPanel), "FloorRevealProcess"),
            new MethodSite(typeof(UIBattleSettingPanel), "WaveRevealProcess"),
            new MethodSite(typeof(UIGachaResultPopup), "StartCardAnim"),
            new MethodSite(typeof(UILoseBookPanel), "RevealLoseBookProcess"),
            new MethodSite(typeof(UIResultRewardDropBookList), "RevealBookProcess"),
            new MethodSite(typeof(UIRewardAlarmCardList), "SlotRevealProcess"),
            new MethodSite(typeof(UIReviewStorySephirahSlot), "RevealSlotProcess"),
            new MethodSite(typeof(UISephirahStoryPanel), "RevealSlotProcess"),
            new MethodSite(typeof(UIPassiveSuccessionList), "RevealAnim"),
            new MethodSite(typeof(UIPassiveSuccessionList), "RevealEquipAnim"),
            new MethodSite(typeof(UIPassiveSuccessionBookListPanel), "RevealAnim"),
            new MethodSite(typeof(UIPassiveSuccessionCenterPanel), "RevealAnim"),
            new MethodSite(typeof(UIPassiveSuccessionEquipBookList), "RevealAnim"),
        };

        /// <summary>Upper bound on back-to-back steps in one frame (a WaitForSeconds(0) loop would spin forever).</summary>
        private const int MaxStepsPerFrame = 32;

        private static readonly AccessTools.FieldRef<WaitForSeconds, float> SecondsRef = FindSecondsField();

        private static readonly MethodInfo WrapMethod = AccessTools.Method(typeof(WaitCarry), nameof(Wrap));

        /// <summary>The length of a WaitForSeconds yield, or null for any other yield value.</summary>
        public static float? WaitLength(object yielded)
        {
            return yielded is WaitForSeconds wait && SecondsRef != null ? SecondsRef(wait) : (float?)null;
        }

        /// <summary>Idempotent: an already wrapped routine is returned as is.</summary>
        public static IEnumerator Wrap(IEnumerator routine)
        {
            return routine == null || routine is Carried ? routine : new Carried(Run(routine));
        }

        /// <summary>
        /// What a patch file targets: each routine's iterator method, plus every method in the routines'
        /// declaring types (and their nested closures) that calls one of them.
        /// </summary>
        public static IEnumerable<MethodBase> PatchTargets(params MethodSite[] sites)
        {
            List<MethodInfo> routines = MethodSite.Resolve(sites).ToList();
            return routines.Cast<MethodBase>().Concat(CallSites(routines)).Distinct();
        }

        /// <summary>
        /// Transpiler body for a patch file. In a routine's own iterator method, wraps the enumerator it
        /// returns. In a caller, wraps the enumerator right after the call. Both are needed: Mono's JIT may
        /// inline the tiny iterator method into a caller, which would bypass the first. Wrapping twice is a no-op.
        /// </summary>
        public static IEnumerable<CodeInstruction> WrapRoutines(IEnumerable<CodeInstruction> instructions, MethodBase method,
            params MethodSite[] sites)
        {
            HashSet<MethodInfo> routines = new HashSet<MethodInfo>(MethodSite.Resolve(sites));
            bool isRoutine = method is MethodInfo self && routines.Contains(self);
            List<CodeInstruction> codes = instructions
                .SelectMany(ci => isRoutine ? WrapReturn(ci) : WrapCall(ci, routines))
                .ToList();
            Log.Info("WaitCarry: " + codes.Count(ci => ci.operand as MethodInfo == WrapMethod)
                + (isRoutine ? " return(s)" : " call(s)") + " wrapped in " + method.DeclaringType.Name + "." + method.Name + ".");
            return codes;
        }

        /// <summary>Marks a wrapped routine so that wrapping twice is a no-op.</summary>
        private sealed class Carried : IEnumerator
        {
            private readonly IEnumerator _body;

            public Carried(IEnumerator body)
            {
                _body = body;
            }

            public object Current => _body.Current;

            public bool MoveNext()
            {
                return _body.MoveNext();
            }

            public void Reset()
            {
                _body.Reset();
            }
        }

        private static AccessTools.FieldRef<WaitForSeconds, float> FindSecondsField()
        {
            FieldInfo field = AccessTools.Field(typeof(WaitForSeconds), "m_Seconds");
            if (field == null)
            {
                Log.Info("WaitForSeconds.m_Seconds not found; WaitCarry passes waits through unchanged.");
                return null;
            }
            return AccessTools.FieldRefAccess<WaitForSeconds, float>(field);
        }

        /// <summary>
        /// Drives <paramref name="routine"/>, replacing each WaitForSeconds with a wait on a deadline.
        /// <c>chainEnd</c> is the deadline of the wait that just finished, while no other yield has
        /// happened since; it is where the next wait starts.
        /// </summary>
        private static IEnumerator Run(IEnumerator routine)
        {
            float? chainEnd = null;
            int frame = -1;
            int steps = 0;
            while (routine.MoveNext())
            {
                float? length = WaitLength(routine.Current);
                if (length == null)
                {
                    chainEnd = null;
                    yield return routine.Current;
                    continue;
                }

                float deadline = (chainEnd ?? Time.time) + length.Value;
                while (Time.time < deadline)
                {
                    yield return null;
                }
                chainEnd = deadline;

                steps = Time.frameCount == frame ? steps + 1 : 1;
                frame = Time.frameCount;
                if (steps >= MaxStepsPerFrame)
                {
                    // Give the frame back; the carry is kept, so the next frame catches up.
                    yield return null;
                }
            }
        }

        private static IEnumerable<CodeInstruction> WrapReturn(CodeInstruction ci)
        {
            return ci.opcode == OpCodes.Ret
                ? new[] { new CodeInstruction(OpCodes.Call, WrapMethod) { labels = ci.labels.ToList() }, new CodeInstruction(OpCodes.Ret) }
                : new[] { ci };
        }

        private static IEnumerable<CodeInstruction> WrapCall(CodeInstruction ci, ICollection<MethodInfo> routines)
        {
            return IsRoutineCall(ci, routines) ? new[] { ci, new CodeInstruction(OpCodes.Call, WrapMethod) } : new[] { ci };
        }

        private static IEnumerable<MethodBase> CallSites(ICollection<MethodInfo> routines)
        {
            return routines
                .Select(m => m.DeclaringType)
                .Distinct()
                .SelectMany(TypeAndNested)
                .SelectMany(t => AccessTools.GetDeclaredMethods(t).Cast<MethodBase>().Concat(AccessTools.GetDeclaredConstructors(t)))
                .Where(m => m.GetMethodBody() != null && Calls(m, routines))
                .Distinct();
        }

        private static bool IsRoutineCall(CodeInstruction ci, ICollection<MethodInfo> routines)
        {
            return (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && ci.operand is MethodInfo m && routines.Contains(m);
        }

        private static bool Calls(MethodBase method, ICollection<MethodInfo> routines)
        {
            try
            {
                return PatchProcessor.GetOriginalInstructions(method).Any(ci => IsRoutineCall(ci, routines));
            }
            catch (Exception e)
            {
                Log.Info("WaitCarry: could not read " + method.DeclaringType.Name + "." + method.Name + ": " + e.Message);
                return false;
            }
        }

        private static IEnumerable<Type> TypeAndNested(Type type)
        {
            return new[] { type }.Concat(type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(TypeAndNested));
        }
    }

    /// <summary>Applies <see cref="WaitCarry.WrapRoutines"/> to every routine in <see cref="WaitCarry.Routines"/>.</summary>
    [HarmonyPatch]
    internal static class CarryUiRoutineWaits
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return WaitCarry.PatchTargets(WaitCarry.Routines);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return WaitCarry.WrapRoutines(instructions, __originalMethod, WaitCarry.Routines);
        }
    }
}

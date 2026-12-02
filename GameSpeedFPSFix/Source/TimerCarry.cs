using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using StoryScene;
using UnityEngine;

namespace GameSpeedFpsFix
{
    /// <summary>Which delta time a timer field accumulates.</summary>
    internal enum TimerClock
    {
        /// <summary>Time.deltaTime.</summary>
        Scaled,

        /// <summary>Time.unscaledDeltaTime (what TimeManager.GetUIDeltaTime returns).</summary>
        Unscaled,
    }

    /// <summary>Where the per-frame tick sits relative to the threshold check.</summary>
    internal enum TickOrder
    {
        /// <summary><c>t += dt; if (t &gt;= T) { t = 0; ... }</c>: the frame that crosses the threshold also fires.</summary>
        TickThenCheck,

        /// <summary><c>if (t &gt;= T) { t = 0; ... } else { t += dt; }</c>: the firing frame's own delta is never counted.</summary>
        CheckThenTick,
    }

    /// <summary>A timer field that a frame-driven method zeroes when it crosses a threshold.</summary>
    internal sealed class TimerSite
    {
        public readonly Type Type;
        public readonly string Method;
        public readonly string Field;
        public readonly TimerClock Clock;
        public readonly TickOrder Order;

        public TimerSite(Type type, string method, string field,
            TimerClock clock = TimerClock.Scaled, TickOrder order = TickOrder.TickThenCheck)
        {
            Type = type;
            Method = method;
            Field = field;
            Clock = clock;
            Order = order;
        }
    }

    /// <summary>
    /// The phase / repeat timers written as <c>t += dt; if (t &gt;= T) { t = 0f; next(); }</c> in Update.
    ///
    /// Zeroing the timer discards the overshoot (t - T), which is up to one frame. A timer that fires
    /// repeatedly, or a chain of phases that share one timer, loses that much per step, so its real
    /// duration grows as the frame rate drops. The same flaw as the clash state timers, without the
    /// extra setup frame.
    ///
    /// <see cref="RewriteResets"/> replaces each <c>t = 0f</c> that follows a threshold check of t with
    /// <c>t = Carry(t, T)</c>, which keeps the overshoot when (and only when) this frame's tick is what
    /// crossed the threshold. Hold-ups by other conditions (t was already past T on an earlier frame)
    /// still reset to zero, and so does every other zeroing in the method.
    ///
    /// Only named fields are touched. A timer whose zero value doubles as a "first frame of this phase"
    /// sentinel (<c>if (t &lt; Mathf.Epsilon)</c>) cannot carry, so none of those are patched.
    ///
    /// Each card or effect has its own patch file that calls <see cref="Transpile"/>. Story and UI timers
    /// are listed in <see cref="Sites"/> and patched by <see cref="CarryTimerOvershoot"/>.
    /// </summary>
    internal static class TimerCarry
    {
        /// <summary>Timers outside battle, patched centrally.</summary>
        public static readonly TimerSite[] Sites =
        {
            new TimerSite(typeof(StoryManager), "Update", "_elapsedFast", TimerClock.Scaled, TickOrder.CheckThenTick),
        };

        /// <summary>
        /// Transpiler body for a patch file: carries the overshoot of <paramref name="field"/> (a field of the
        /// patched method's declaring type) at each of its threshold resets in that method.
        /// </summary>
        public static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, MethodBase method,
            string field, TimerClock clock = TimerClock.Scaled, TickOrder order = TickOrder.TickThenCheck)
        {
            List<CodeInstruction> codes = instructions.ToList();
            FieldInfo fieldInfo = AccessTools.Field(method.DeclaringType, field);
            if (fieldInfo == null)
            {
                MethodSite.Missing(method.DeclaringType.Name + "." + field);
                return codes;
            }
            MethodInfo hook = HookFor(clock, order);
            List<CodeInstruction> rewritten = RewriteResets(codes, fieldInfo, hook);
            int carried = rewritten.Count(ci => ci.operand as MethodInfo == hook) - codes.Count(ci => ci.operand as MethodInfo == hook);
            Log.Info("TimerCarry: " + carried + " reset(s) of " + field + " carry overshoot in "
                + method.DeclaringType.Name + "." + method.Name + ".");
            return rewritten;
        }

        /// <summary>
        /// Time past <paramref name="threshold"/> that belongs to the next period or phase, given the delta
        /// time of the frame that is firing. Zero unless that frame's tick is what crossed the threshold.
        /// </summary>
        public static float Carry(float elapsed, float threshold, float frameDelta, TickOrder order)
        {
            // CheckThenTick fires a frame after the crossing tick and never counts the firing frame's delta.
            float pending = order == TickOrder.CheckThenTick ? frameDelta : 0f;
            float overshoot = elapsed - threshold;
            bool crossedJustNow = overshoot >= 0f && overshoot < frameDelta;
            return crossedJustNow ? Mathf.Min(overshoot + pending, threshold) : 0f;
        }

        // IL hooks, one per (clock, order): (float elapsed, float threshold) -> float carry.
        public static float CarryScaled(float elapsed, float threshold)
        {
            return Carry(elapsed, threshold, Time.deltaTime, TickOrder.TickThenCheck);
        }

        public static float CarryUnscaled(float elapsed, float threshold)
        {
            return Carry(elapsed, threshold, Time.unscaledDeltaTime, TickOrder.TickThenCheck);
        }

        public static float CarryScaledCheckFirst(float elapsed, float threshold)
        {
            return Carry(elapsed, threshold, Time.deltaTime, TickOrder.CheckThenTick);
        }

        public static float CarryUnscaledCheckFirst(float elapsed, float threshold)
        {
            return Carry(elapsed, threshold, Time.unscaledDeltaTime, TickOrder.CheckThenTick);
        }

        public static MethodInfo HookFor(TimerClock clock, TickOrder order)
        {
            return AccessTools.Method(typeof(TimerCarry),
            clock == TimerClock.Scaled
                ? (order == TickOrder.TickThenCheck ? nameof(CarryScaled) : nameof(CarryScaledCheckFirst))
                : (order == TickOrder.TickThenCheck ? nameof(CarryUnscaled) : nameof(CarryUnscaledCheckFirst)));
        }

        /// <summary>
        /// Rewrites <c>this.F = 0f</c> into <c>this.F = hook(this.F, T)</c>, where T is the threshold from the
        /// most recent <c>this.F &gt;= T</c> / <c>this.F &gt; T</c> check before it in the method body.
        /// </summary>
        public static List<CodeInstruction> RewriteResets(List<CodeInstruction> codes, FieldInfo field, MethodInfo hook)
        {
            List<CodeInstruction> result = new List<CodeInstruction>(codes.Count + 16);
            List<CodeInstruction> threshold = null;
            for (int i = 0; i < codes.Count; i++)
            {
                if (IsThisFieldLoad(codes, i, field))
                {
                    threshold = ThresholdOperand(codes, i + 1) ?? threshold;
                }
                if (threshold != null && IsZeroStoreToThisField(codes, i, field))
                {
                    result.AddRange(CarryLoad(field, threshold, hook, codes[i].labels));
                    continue;
                }
                result.Add(codes[i]);
            }
            return result;
        }

        private static IEnumerable<CodeInstruction> CarryLoad(FieldInfo field, List<CodeInstruction> threshold,
            MethodInfo hook, List<Label> labels)
        {
            return new[] { new CodeInstruction(OpCodes.Ldarg_0) { labels = labels.ToList() }, new CodeInstruction(OpCodes.Ldfld, field) }
                .Concat(threshold.Select(ci => new CodeInstruction(ci.opcode, ci.operand)))
                .Concat(new[] { new CodeInstruction(OpCodes.Call, hook) });
        }

        private static bool SameField(object operand, FieldInfo field)
        {
            return operand is FieldInfo f && f.DeclaringType == field.DeclaringType && f.Name == field.Name;
        }

        private static bool IsThisFieldLoad(List<CodeInstruction> codes, int i, FieldInfo field)
        {
            return i > 0 && codes[i].opcode == OpCodes.Ldfld && SameField(codes[i].operand, field) && codes[i - 1].IsLdarg(0);
        }

        /// <summary>At index i: <c>ldarg.0 (i-1); ldc.r4 0 (i); stfld F (i+1)</c>.</summary>
        private static bool IsZeroStoreToThisField(List<CodeInstruction> codes, int i, FieldInfo field)
        {
            return i > 0 && i + 1 < codes.Count
            && codes[i - 1].IsLdarg(0)
            && codes[i].opcode == OpCodes.Ldc_R4 && codes[i].operand is float f && f == 0f
            && codes[i + 1].opcode == OpCodes.Stfld && SameField(codes[i + 1].operand, field);
        }

        private static readonly HashSet<OpCode> Comparisons = new HashSet<OpCode>
        {
            OpCodes.Blt, OpCodes.Blt_S, OpCodes.Blt_Un, OpCodes.Blt_Un_S,
            OpCodes.Ble, OpCodes.Ble_S, OpCodes.Ble_Un, OpCodes.Ble_Un_S,
            OpCodes.Bge, OpCodes.Bge_S, OpCodes.Bge_Un, OpCodes.Bge_Un_S,
            OpCodes.Bgt, OpCodes.Bgt_S, OpCodes.Bgt_Un, OpCodes.Bgt_Un_S,
            OpCodes.Clt, OpCodes.Clt_Un, OpCodes.Cgt, OpCodes.Cgt_Un,
        };

        private const int MaxThresholdLength = 3;

        /// <summary>
        /// The instructions that push the right-hand side of a comparison starting at <paramref name="start"/>
        /// (a constant, a field of this, a static, a local or an argument-free getter), or null when the field
        /// load at start-1 is not the left operand of a comparison (for example, the read in <c>t += dt</c>).
        /// </summary>
        private static List<CodeInstruction> ThresholdOperand(List<CodeInstruction> codes, int start)
        {
            List<CodeInstruction> run = codes.Skip(start).Take(MaxThresholdLength + 1)
                .TakeWhile(ci => !Comparisons.Contains(ci.opcode))
                .ToList();
            bool endsInComparison = start + run.Count < codes.Count && Comparisons.Contains(codes[start + run.Count].opcode);
            return endsInComparison && run.Count > 0 && run.Count <= MaxThresholdLength && run.All(IsPureLoad) ? run : null;
        }

        private static bool IsPureLoad(CodeInstruction ci)
        {
            return ci.IsLdarg() || ci.IsLdloc() || ci.opcode == OpCodes.Ldc_R4 || ci.opcode == OpCodes.Conv_R4
            || ci.opcode == OpCodes.Ldfld || ci.opcode == OpCodes.Ldsfld
            || ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                && ci.operand is MethodInfo m && m.GetParameters().Length == 0 && m.ReturnType == typeof(float));
        }
    }

    /// <summary>Applies <see cref="TimerCarry.Transpile"/> to every timer in <see cref="TimerCarry.Sites"/>.</summary>
    [HarmonyPatch]
    internal static class CarryTimerOvershoot
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return MethodSite.Resolve(TimerCarry.Sites.Select(site => new MethodSite(site.Type, site.Method)))
                .Distinct()
                .Cast<MethodBase>();
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Sites
                .Where(site => site.Type == __originalMethod.DeclaringType && site.Method == __originalMethod.Name)
                .Aggregate(instructions, (codes, site) => TimerCarry.Transpile(codes, __originalMethod, site.Field, site.Clock, site.Order));
        }
    }
}

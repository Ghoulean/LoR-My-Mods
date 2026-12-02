using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Debug script.
    ///
    /// <c>BattleAttackEffectTester.Update</c>: repeating timer (every 0.5 s). Carries the overshoot of <c>elapsed</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(BattleAttackEffectTester), "Update")]
    internal static class BattleAttackEffectTesterPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "elapsed");
        }
    }
}

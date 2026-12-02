using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Nostalgic Embrace of the Old Days (900403, Happy Teddy Bear).
    ///
    /// <c>CreatureBattleEffect_TeddyHeart.Update</c>: repeating timer (the heart turns every 1 s). Carries the overshoot of <c>_elapsed</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(CreatureBattleEffect_TeddyHeart), "Update")]
    internal static class NostalgicEmbraceOfOldDays
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsed");
        }
    }
}

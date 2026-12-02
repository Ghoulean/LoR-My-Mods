using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Raging Storm: Love (606001).
    ///
    /// <c>FarAreaEffect_LiuSection1_Liu1_Atk2.Update</c>: phases share one timer. Carries the overshoot of <c>_elapsed</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(FarAreaEffect_LiuSection1_Liu1_Atk2), "Update")]
    internal static class RagingStormLove
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsed");
        }
    }
}

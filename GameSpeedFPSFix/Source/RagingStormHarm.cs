using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Raging Storm: Harm (601014).
    ///
    /// <c>FarAreaEffect_LiuSection2_Lowell_Atk.Update</c>: phases share one timer. Carries the overshoot of <c>_elapsed</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(FarAreaEffect_LiuSection2_Lowell_Atk), "Update")]
    internal static class RagingStormHarm
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsed");
        }
    }
}

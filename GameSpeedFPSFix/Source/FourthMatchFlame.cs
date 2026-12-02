using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Fourth Match Flame (9901101, 910001); The Will to Stand up Straight (9910011).
    ///
    /// <c>FarAreaEffect_EGO_ScorchedGirl_Charge.Update</c>: phases share one timer. Carries the overshoot of <c>_elapsed</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(FarAreaEffect_EGO_ScorchedGirl_Charge), "Update")]
    internal static class FourthMatchFlame
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsed");
        }
    }
}

using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Magnificent End (9904415); Faint Aroma (910024).
    ///
    /// <c>FarAreaEffect_EGO_Alriune_Second.Update</c>: phases share one timer. Carries the overshoot of <c>_elapsed</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(FarAreaEffect_EGO_Alriune_Second), "Update")]
    internal static class FaintAroma
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsed");
        }
    }
}

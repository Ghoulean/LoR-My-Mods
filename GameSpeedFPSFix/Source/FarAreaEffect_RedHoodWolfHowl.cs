using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// No card found (not referenced in code or card data).
    ///
    /// <c>FarAreaEffect_RedHoodWolfHowl.Update</c>: phases share one timer. Carries the overshoot of <c>e</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(FarAreaEffect_RedHoodWolfHowl), "Update")]
    internal static class FarAreaEffect_RedHoodWolfHowlPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "e");
        }
    }
}

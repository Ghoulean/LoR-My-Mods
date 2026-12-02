using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Porccubus map.
    ///
    /// <c>PorccubusMapManager.Update</c>: repeating timer (dialogue state every 1 s). Carries the overshoot of <c>_elapsedChangeDlgState</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(PorccubusMapManager), "Update")]
    internal static class PorccubusMapManagerPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsedChangeDlgState");
        }
    }
}

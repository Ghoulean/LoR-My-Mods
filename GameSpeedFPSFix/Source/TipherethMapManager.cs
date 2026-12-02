using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// No stage found (not referenced in code).
    ///
    /// <c>TipherethMapManager.Update</c>: repeating timer (day/night cycle). Carries the overshoot of <c>_elapsedDay</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(TipherethMapManager), "Update")]
    internal static class TipherethMapManagerPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsedDay");
        }
    }
}

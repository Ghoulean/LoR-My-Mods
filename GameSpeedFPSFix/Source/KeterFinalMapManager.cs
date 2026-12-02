using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Keter's Realization map.
    ///
    /// <c>KeterFinalMapManager.Update</c>: repeating timer (dialogue colours every 3 s). Carries the overshoot of <c>_elapsedChangeColor</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(KeterFinalMapManager), "Update")]
    internal static class KeterFinalMapManagerPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsedChangeColor");
        }
    }
}

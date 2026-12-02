using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Today's Shy Look map.
    ///
    /// <c>ShyLookTodayMapManager.Update</c>: repeating timer (a new face every 0.5 s). Carries the overshoot of <c>_elapsedUpdateFace</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(ShyLookTodayMapManager), "Update")]
    internal static class ShyLookTodayMapManagerPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsedUpdateFace");
        }
    }
}

using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Darkness (9908114); Lamp (910041); Surveillance (9908521).
    ///
    /// <c>FarAreaEffect_EGO_BigBird_Darkness.Update</c>: repeating timer (a particle every 1.5 s). Carries the overshoot of <c>_elapsedParticle</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(FarAreaEffect_EGO_BigBird_Darkness), "Update")]
    internal static class Lamp
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsedParticle");
        }
    }
}

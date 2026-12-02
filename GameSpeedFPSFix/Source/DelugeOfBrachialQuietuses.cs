using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Deluge of Brachial Quietuses (705013, 703918, 707906).
    ///
    /// <c>FarAreaEffect_Pluto.Update</c> and <c>FarAreaEffect_Pluto_2.Update</c>: phases share one timer. Carries the overshoot of <c>_elapsed</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class DelugeOfBrachialQuietuses
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return MethodSite.Resolve(new[]
            {
                new MethodSite(typeof(FarAreaEffect_Pluto), "Update"),
                new MethodSite(typeof(FarAreaEffect_Pluto_2), "Update"),
            });
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsed");
        }
    }
}

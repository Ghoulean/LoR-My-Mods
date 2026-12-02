using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Inevitable Bullet (9902502, 920005); Request (1100005).
    ///
    /// <c>FarAreaEffect_EGO_Freischutz_2ndBullet.Update</c>: phases share one timer. Carries the overshoot of <c>_elapsed</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(FarAreaEffect_EGO_Freischutz_2ndBullet), "Update")]
    internal static class InevitableBullet
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsed");
        }
    }
}

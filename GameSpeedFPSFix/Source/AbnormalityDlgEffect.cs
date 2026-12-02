using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Abnormality dialogue text jitter.
    ///
    /// <c>AbnormalityDlgEffect.AnimateVertex</c>: loop paced by WaitForSeconds. Runs it on a carried schedule (see <see cref="WaitCarry"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class AbnormalityDlgEffectPatch
    {
        private static readonly MethodSite[] Routines =
        {
            new MethodSite(typeof(AbnormalityDlgEffect), "AnimateVertex"),
        };

        private static IEnumerable<MethodBase> TargetMethods()
        {
            return WaitCarry.PatchTargets(Routines);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return WaitCarry.WrapRoutines(instructions, __originalMethod, Routines);
        }
    }
}

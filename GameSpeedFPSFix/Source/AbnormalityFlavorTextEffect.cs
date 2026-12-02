using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Abnormality flavour text jitter.
    ///
    /// <c>AbnormalityFlavorTextEffect.AnimateVertexColors</c>: loop paced by WaitForSeconds. Runs it on a carried schedule (see <see cref="WaitCarry"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class AbnormalityFlavorTextEffectPatch
    {
        private static readonly MethodSite[] Routines =
        {
            new MethodSite(typeof(AbnormalityFlavorTextEffect), "AnimateVertexColors"),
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

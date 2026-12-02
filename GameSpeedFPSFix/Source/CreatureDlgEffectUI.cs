using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Abnormality battle dialogue: typewriter text and text jitter.
    ///
    /// <c>CreatureDlgEffectUI.DisplayStr</c> and <c>CreatureDlgEffectUI.AnimateVertexColors</c>: loops paced by WaitForSeconds. Runs them on a carried schedule (see <see cref="WaitCarry"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class CreatureDlgEffectUIPatch
    {
        private static readonly MethodSite[] Routines =
        {
            new MethodSite(typeof(CreatureDlgEffectUI), "DisplayStr"),
            new MethodSite(typeof(CreatureDlgEffectUI), "AnimateVertexColors"),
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

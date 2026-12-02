using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Dice ability text that pops up line by line during clashes.
    ///
    /// <c>BattleActionTypoUI.NewActionTextRoutine</c>: loop paced by WaitForSeconds. Runs it on a carried schedule (see <see cref="WaitCarry"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class NewActionTextRoutine
    {
        private static readonly MethodSite[] Routines =
        {
            new MethodSite(typeof(BattleActionTypoUI), "NewActionTextRoutine"),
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

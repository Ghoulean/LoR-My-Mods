using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Older dice ability text routine. It has no callers in the game.
    ///
    /// <c>BattleUnitDiceActionUI.ActionTextRoutine</c>: loop paced by WaitForSeconds. Runs it on a carried schedule (see <see cref="WaitCarry"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class ActionTextRoutine
    {
        private static readonly MethodSite[] Routines =
        {
            new MethodSite(typeof(BattleUnitDiceActionUI), "ActionTextRoutine"),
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

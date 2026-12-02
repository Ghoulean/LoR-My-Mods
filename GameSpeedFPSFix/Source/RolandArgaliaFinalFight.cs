using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Card 707098, Roland's finishing blow in the scene after defeating Argalia (no English name).
    ///
    /// <c>TwistedArgaliaDeadAction.MoveCustom</c> is a custom move run inside MoveRoutine. It ignores the
    /// deltaTime argument it is given and reads Time.deltaTime itself, so under <see cref="SubstepRoutine"/> it
    /// would count the whole frame once per substep. Points its time reads at <see cref="MoveClock"/>.
    /// </summary>
    [HarmonyPatch(typeof(TwistedArgaliaDeadAction), "MoveCustom")]
    internal static class RolandArgaliaFinalFight
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return MoveClock.Redirect(instructions, __originalMethod);
        }
    }
}

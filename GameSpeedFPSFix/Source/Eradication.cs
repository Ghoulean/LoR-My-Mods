using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Eradication (605001). The motion toggle has no callers in the game.
    ///
    /// <c>FarAreaeffect_Gloria.MotionChanger</c>: loop paced by WaitForSeconds. Runs it on a carried schedule (see <see cref="WaitCarry"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class Eradication
    {
        private static readonly MethodSite[] Routines =
        {
            new MethodSite(typeof(FarAreaeffect_Gloria), "MotionChanger"),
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

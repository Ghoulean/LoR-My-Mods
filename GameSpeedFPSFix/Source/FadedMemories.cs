using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Powder of Life, Agony of the Deprived, Grief of the Deprived (Chesed); Those who are Faithful and Trustworthy (9910017); Faded Memories (910039).
    ///
    /// <c>FarAreaEffect_Ozma_Special.Update</c>: phases share one timer. Carries the overshoot of <c>_elapsed</c> at each reset (see <see cref="TimerCarry"/>).
    /// </summary>
    [HarmonyPatch(typeof(FarAreaEffect_Ozma_Special), "Update")]
    internal static class FadedMemories
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return TimerCarry.Transpile(instructions, __originalMethod, "_elapsed");
        }
    }
}

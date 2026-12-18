using System;
using HarmonyLib;
using UI;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The library's full-screen change animation (UIBgScreenChangeAnim): sending an invitation, leaving reception
    /// setup, entering a battle or the result screen. StartBg starts it; an animation event then switches the screen
    /// (OnChangeVisual) and another ends it (OnEndAnim). Until the switch, the old screen is still up and reads as
    /// settled, so wait_for_input returned it (seen after send_invitation and after back from reception setup).
    /// Nothing in the game marks the stretch before the switch, so StartBg and OnEndAnim are hooked.
    /// </summary>
    internal static class ScreenChange
    {
        // An animation cut short by a scene load never sends OnEndAnim; don't read busy forever after one.
        private const float MaxSeconds = 5f;

        private static float _startedAt = -1;

        public static void Install(Harmony harmony, Action<string> log)
        {
            try
            {
                harmony.Patch(AccessTools.Method(typeof(UIBgScreenChangeAnim), nameof(UIBgScreenChangeAnim.StartBg)),
                    postfix: new HarmonyMethod(typeof(ScreenChange), nameof(Started)));
                harmony.Patch(AccessTools.Method(typeof(UIBgScreenChangeAnim), nameof(UIBgScreenChangeAnim.OnEndAnim)),
                    postfix: new HarmonyMethod(typeof(ScreenChange), nameof(Ended)));
            }
            catch (Exception e)
            {
                log("Screen changes: could not hook UIBgScreenChangeAnim; wait_for_input may return a screen that is "
                    + "about to change. " + e.Message);
            }
        }

        /// <summary>Whether a screen change animation is running.</summary>
        public static bool Running()
        {
            return _startedAt >= 0 && Time.realtimeSinceStartup - _startedAt < MaxSeconds;
        }

        private static void Started()
        {
            _startedAt = Time.realtimeSinceStartup;
        }

        private static void Ended()
        {
            _startedAt = -1;
        }
    }
}

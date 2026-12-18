using System;
using System.Collections.Generic;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Refuses tools while something covers the screen that the game lets a player do only one thing with. The
    /// semantic tools act on the game's models and panels directly, so without this they would act under it:
    /// - a tutorial panel (UITutorialAutoAlarmTemplate): it takes every click to show its next phase, and
    ///   UIControlManager drops keyboard and controller input while one is open (IsOpenedTutorialPanel);
    /// - a manual page shown as a tutorial (UIManualPanel.OpenTutorialManual): a click turns it, its cancel closes it;
    /// - a library announcement (a floor opening, a level up): a click moves it on;
    /// - an alarm popup (UIAlarmPopup) or the mod loader's Error Log: only its buttons respond.
    /// Read-only tools never reach this (McpServer.Gate). The raw mouse tools pass: they go through the game's own
    /// raycast, so the game decides what a click reaches.
    /// </summary>
    internal static class ScreenGate
    {
        private static readonly HashSet<string> RawMouse = new HashSet<string> { "click", "click_at", "hover", "scroll", "right_click" };

        /// <summary>Whether a tool only reads (its readOnlyHint); those always pass. Set at startup.</summary>
        public static Func<string, bool> IsReadOnly { get; set; } = _ => false;

        /// <summary>
        /// The tools the gate lets through right now, in their order: the state's tools_now offers only what would
        /// run. Called while the state is read, on the main thread.
        /// </summary>
        public static List<object> Allowed(List<object> tools)
        {
            var allowed = new List<object>();
            foreach (object entry in tools)
            {
                string tool = entry as string;
                if (tool == null || RawMouse.Contains(tool) || IsReadOnly(tool) || Check(tool) == null)
                {
                    allowed.Add(entry);
                }
            }
            return allowed;
        }

        public static string Refusal(string tool)
        {
            if (RawMouse.Contains(tool))
            {
                return null;
            }
            return MainThread.Run(() =>
            {
                using (SceneObjects.Read())
                {
                    return Check(tool);
                }
            });
        }

        private static string Check(string tool)
        {
            if (Tutorials.ActivePanel() != null)
            {
                return tool == "continue_tutorial" ? null
                    : "A tutorial panel covers the screen, and the game takes no other input until it closes: continue_tutorial "
                        + "shows its next step (read 'tutorial' in the state). Nothing was done.";
            }
            if (Manual.TutorialPage() != null)
            {
                return tool == "continue_tutorial" || tool == "close_manual" || tool == "escape" ? null
                    : "The game shows a manual page as a tutorial and takes no other input until it closes: continue_tutorial "
                        + "turns it, close_manual ends it. Nothing was done.";
            }
            if (Announcements.Open())
            {
                return tool == "advance" ? null
                    : "An announcement covers the screen ('announcement' in the state); advance moves it on. Nothing was done.";
            }
            if (Flow.PopupOpen())
            {
                return tool == "answer_popup" ? null
                    : "A popup is open ('popup' in the state), and the game takes no other input until it's answered: "
                        + "answer_popup. Nothing was done.";
            }
            return null;
        }
    }
}

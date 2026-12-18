using System;
using System.Collections.Generic;
using HarmonyLib;
using RuinaMCP.Mcp;
using TMPro;
using UI;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The game's own windows over any screen: the Escape menu, the Options window, and the story screen's
    /// playback buttons and conversation log. Each tool presses the button a player would, through the game's
    /// handler for it.
    /// </summary>
    internal static class GameWindows
    {
        // ---------- the Escape menu (UIEscPanel) ----------

        // UIEscPanel.OnClickEvent's indexes (its UIEscButtonType): Replay is the Resume button.
        private static readonly string[] MenuOptions = { "resume", "manual", "options", "return_to_title", "quit" };

        private static UIEscPanel OpenMenu()
        {
            return Flow.Overlay() == "menu" ? OpenPopup(UIPopupType.Esc) as UIEscPanel : null;
        }

        private static UIPopup OpenPopup(UIPopupType type)
        {
            UIPopupWindowManager manager = SceneObjects.Singleton<UIPopupWindowManager>();
            if (manager == null || manager.popupPanels == null || (int)type >= manager.popupPanels.Count)
            {
                return null;
            }
            UIPopup panel = manager.popupPanels[(int)type];
            return panel != null && panel.IsOpened() ? panel : null;
        }

        /// <summary>The menu's buttons with the labels they show, for the state while the menu is open.</summary>
        public static List<object> MenuButtons()
        {
            UIEscPanel menu = OpenMenu();
            var list = new List<object>();
            if (menu == null || menu.buttons == null)
            {
                return list;
            }
            for (int i = 0; i < MenuOptions.Length && i < menu.buttons.Length; i++)
            {
                // The Quit button is hidden on Xbox (UIEscPanel.Open); list only the buttons a player sees.
                if (menu.buttons[i] == null || !menu.buttons[i].gameObject.activeInHierarchy)
                {
                    continue;
                }
                TextMeshProUGUI text = menu.buttons[i].GetComponentInChildren<TextMeshProUGUI>(false);
                list.Add(new JsonObject { { "option", MenuOptions[i] }, { "label", StateReader.Clean(text != null ? text.text : "") } });
            }
            return list;
        }

        public static JsonObject ChooseMenuOption(string option)
        {
            UIEscPanel menu = OpenMenu();
            if (menu == null)
            {
                throw new ToolException("The game menu isn't open. escape opens it.");
            }
            int index = Array.IndexOf(MenuOptions, option);
            menu.OnClickEvent(index);
            var result = new JsonObject { { "chose", option } };
            switch (option)
            {
                case "manual":
                    result["next"] = "The manual opens over the menu: get_manual, close_manual.";
                    break;
                case "options":
                    result["next"] = "The Options window opens: get_options, set_options, close_options.";
                    break;
                case "return_to_title":
                    result["next"] = "In a battle the game asks first (see 'popup'; a reception's battle is lost). "
                        + "Then the title screen opens. Call wait_for_input.";
                    break;
                case "quit":
                    result["next"] = "The game closes, and this server with it.";
                    break;
                default:
                    result["next"] = "The menu closed.";
                    break;
            }
            return result;
        }

        // ---------- the Options window (UIOptionWindow) ----------

        private static UIOptionWindow OptionsWindow()
        {
            UIOptionWindow window = OpenPopup(UIPopupType.Option) as UIOptionWindow;
            if (window == null)
            {
                throw new ToolException("The Options window isn't open. choose_menu_option options opens it (title "
                    + "screen: choose_title_option settings).");
            }
            return window;
        }

        public static JsonObject GetOptions()
        {
            UIOptionWindow w = OptionsWindow();
            var result = new JsonObject
            {
                { "master_volume", w.allSound.GetValue() },
                { "bgm_volume", w.bgmSound.GetValue() },
                { "sfx_volume", w.effectSound.GetValue() },
                { "voice_volume", w.voiceSound.GetValue() },
                { "language", DropdownJson(w.languageDropdown) },
            };
            // Resolution, display mode and texture quality are a PC-only panel (UIOptionWindow.pcOnlyPanel).
            if (w.pcOnlyPanel == null || w.pcOnlyPanel.activeInHierarchy)
            {
                result["resolution"] = DropdownJson(w.resolutionDropdown);
                result["display_mode"] = DropdownJson(w.displayDropdown);
                result["texture_quality"] = DropdownJson(w.texQualityDropdown);
            }
            result["note"] = "Changes take effect when the window closes: close_options (the game's Confirm and Exit, "
                + "its only way out) applies everything shown here.";
            return result;
        }

        private static JsonObject DropdownJson(TMP_Dropdown d)
        {
            var options = new List<object>();
            foreach (TMP_Dropdown.OptionData o in d.options)
            {
                options.Add(StateReader.Clean(o.text));
            }
            var j = new JsonObject { { "value", StateReader.Clean(d.options[d.value].text) }, { "options", options } };
            if (!d.interactable)
            {
                // Greyed out: the language outside the title screen (UIOptionWindow.SetInteractableLanguage).
                j["locked"] = true;
            }
            return j;
        }

        public static JsonObject SetOptions(JsonObject args)
        {
            UIOptionWindow w = OptionsWindow();
            var changed = new List<object>();
            if (args.ContainsKey("reset_volume") && Args.Bool(args, "reset_volume"))
            {
                w.ResetSound();
                changed.Add("reset_volume");
            }
            SetVolume(args, "master_volume", w.allSound, changed);
            SetVolume(args, "bgm_volume", w.bgmSound, changed);
            SetVolume(args, "sfx_volume", w.effectSound, changed);
            SetVolume(args, "voice_volume", w.voiceSound, changed);
            SetDropdown(args, "language", w.languageDropdown, changed);
            SetDropdown(args, "resolution", w.resolutionDropdown, changed);
            SetDropdown(args, "display_mode", w.displayDropdown, changed);
            SetDropdown(args, "texture_quality", w.texQualityDropdown, changed);
            if (changed.Count == 0)
            {
                throw new ToolException("Nothing to set: give at least one setting (see get_options).");
            }
            JsonObject now = GetOptions();
            now["changed"] = changed;
            return now;
        }

        private static void SetVolume(JsonObject args, string name, UIOptionSoundBar bar, List<object> changed)
        {
            int? volume = Args.OptionalInt(args, name);
            if (volume == null)
            {
                return;
            }
            // The bar's slider drives its number and fill (UIOptionSoundBar.OnValueChanged), as dragging it does.
            Traverse.Create(bar).Field("slider").GetValue<UnityEngine.UI.Slider>().value = volume.Value / 100f;
            changed.Add(name);
        }

        private static void SetDropdown(JsonObject args, string name, TMP_Dropdown dropdown, List<object> changed)
        {
            string value = Args.OptionalStr(args, name);
            if (value == null)
            {
                return;
            }
            if (!dropdown.isActiveAndEnabled)
            {
                throw new ToolException("This game has no " + name + " setting.");
            }
            if (!dropdown.interactable)
            {
                throw new ToolException("The " + name + " dropdown is greyed out here.");
            }
            int index = dropdown.options.FindIndex(o => string.Equals(StateReader.Clean(o.text), value, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                var names = dropdown.options.ConvertAll(o => StateReader.Clean(o.text));
                throw new ToolException("'" + value + "' isn't one of the " + name + " options: " + string.Join(", ", names.ToArray()) + ".");
            }
            dropdown.value = index;
            changed.Add(name);
        }

        public static JsonObject CloseOptions()
        {
            UIOptionWindow w = OptionsWindow();
            w.ApplyAndClose();
            return new JsonObject { { "closed", true }, { "applied", true } };
        }

        // ---------- the story screen (StoryScene.StoryManager) ----------

        private static readonly AccessTools.FieldRef<StoryScene.StoryManager, bool> AutoOn =
            AccessTools.FieldRefAccess<StoryScene.StoryManager, bool>("autoClick");

        private static readonly AccessTools.FieldRef<StoryScene.StoryManager, bool> FastOn =
            AccessTools.FieldRefAccess<StoryScene.StoryManager, bool>("_fastToggleOn");

        private static readonly AccessTools.FieldRef<StoryScene.StoryManager, DialogLogManager> LogOf =
            AccessTools.FieldRefAccess<StoryScene.StoryManager, DialogLogManager>("dialogLogManager");

        private static StoryScene.StoryManager RequireStory()
        {
            StoryScene.StoryManager story = InputActions.ActiveStory();
            if (story == null)
            {
                throw new ToolException("No story is playing.");
            }
            return story;
        }

        /// <summary>The playback buttons' states, for the state's 'story'.</summary>
        public static void AddPlayback(StoryScene.StoryManager story, JsonObject into)
        {
            into["auto"] = AutoOn(story);
            into["fast_forward"] = FastOn(story);
        }

        public static JsonObject SetStoryPlayback(bool? auto, bool? fastForward)
        {
            StoryScene.StoryManager story = RequireStory();
            if (auto == null && fastForward == null)
            {
                throw new ToolException("Give auto, fast_forward or both.");
            }
            // Each is a toggle button; press it only when it should change. A null event counts as a controller
            // press, which both handlers accept.
            if (auto != null && auto.Value != AutoOn(story))
            {
                story.OnClickAutoButton(null);
            }
            if (fastForward != null && fastForward.Value != FastOn(story))
            {
                story.OnClickFastButton();
            }
            var result = new JsonObject();
            AddPlayback(story, result);
            return result;
        }

        // ---------- story choices (StorySelectOptionPopup) ----------

        private static readonly AccessTools.FieldRef<StoryScene.StoryManager, StorySelectOptionPopup> ChoicePopupOf =
            AccessTools.FieldRefAccess<StoryScene.StoryManager, StorySelectOptionPopup>("storySelectOptionPopup");

        private static readonly AccessTools.FieldRef<StorySelectOptionSlot, StorySelectOptionPopup> SlotPanel =
            AccessTools.FieldRefAccess<StorySelectOptionSlot, StorySelectOptionPopup>("panel");

        // The choice popup whose choice was confirmed. It stays open while the choice's film animation plays and the
        // next story loads, so without this the state would keep offering choices that no longer take input.
        private static StorySelectOptionPopup _chosen;

        /// <summary>Hooks the story choices so the state knows when one was confirmed, by any route.</summary>
        public static void Install(Harmony harmony, Action<string> log)
        {
            try
            {
                harmony.Patch(AccessTools.Method(typeof(StorySelectOptionSlot), nameof(StorySelectOptionSlot.SetData)),
                    prefix: new HarmonyMethod(typeof(GameWindows), nameof(WrapChoice)));
                harmony.Patch(AccessTools.Method(typeof(StorySelectOptionPopup), nameof(StorySelectOptionPopup.Open)),
                    postfix: new HarmonyMethod(typeof(GameWindows), nameof(ChoicesOpened)));
            }
            catch (Exception e)
            {
                log("Story choices: could not hook StorySelectOptionSlot; the state may list choices after one is made. "
                    + e.Message);
            }
        }

        // Runs the slot's action (what the confirmation popup's yes calls) after noting the choice was made.
        private static void WrapChoice(StorySelectOptionSlot __instance, ref StorySelectOptionSlot.DelegateEvent del)
        {
            StorySelectOptionSlot.DelegateEvent original = del;
            del = () =>
            {
                _chosen = SlotPanel(__instance);
                original?.Invoke();
            };
        }

        private static void ChoicesOpened()
        {
            _chosen = null;
        }

        /// <summary>True while a confirmed choice plays out (its animation, then the next story loading).</summary>
        public static bool StoryChoiceMade(StoryScene.StoryManager story)
        {
            StorySelectOptionPopup popup = story != null ? ChoicePopupOf(story) : null;
            return popup != null && popup == _chosen && popup.gameObject.activeInHierarchy;
        }

        private static StorySelectOptionPopup OpenChoices(StoryScene.StoryManager story)
        {
            StorySelectOptionPopup popup = story != null ? ChoicePopupOf(story) : null;
            return popup != null && popup.gameObject.activeInHierarchy && popup != _chosen ? popup : null;
        }

        /// <summary>The choice buttons a story shows at a branch (the Black Silence's ending), or null.</summary>
        public static List<object> StoryChoices(StoryScene.StoryManager story)
        {
            StorySelectOptionPopup popup = OpenChoices(story);
            if (popup == null)
            {
                return null;
            }
            var list = new List<object>();
            for (int i = 0; i < popup.selectOptionSlots.Count; i++)
            {
                var slot = Traverse.Create(popup.selectOptionSlots[i]);
                var choice = new JsonObject
                {
                    { "index", i },
                    { "text", StateReader.Clean(slot.Field("text").GetValue<TextMeshProUGUI>().text) },
                };
                if (!slot.Field("isValid").GetValue<bool>())
                {
                    // Greyed out, with the condition the game shows under it.
                    choice["available"] = false;
                    choice["condition"] = StateReader.Clean(slot.Field("subText").GetValue<TextMeshProUGUI>().text);
                }
                list.Add(choice);
            }
            return list;
        }

        public static JsonObject ChooseStoryOption(int index)
        {
            StorySelectOptionPopup popup = OpenChoices(InputActions.ActiveStory());
            if (popup == null)
            {
                throw new ToolException("The story isn't showing choices.");
            }
            InputActions.RequireStoryUncovered();
            if (index < 0 || index >= popup.selectOptionSlots.Count)
            {
                throw new ToolException("No choice " + index + "; see story.choices.");
            }
            StorySelectOptionSlot slot = popup.selectOptionSlots[index];
            if (!Traverse.Create(slot).Field("isValid").GetValue<bool>())
            {
                throw new ToolException("That choice is greyed out.");
            }
            // StorySelectOptionSlot.OnButtonSubmit ignores presses for 2 s after the choices appear.
            if (!popup.waitForSelect)
            {
                throw new ToolException("The choices aren't taking input yet. Call wait_for_input, then try again.");
            }
            slot.OnButtonSubmit();
            return new JsonObject { { "chose", index }, { "next", "The game asks to confirm in a popup (see 'popup'; answer_popup yes)." } };
        }

        public static JsonObject OpenStoryLog()
        {
            StoryScene.StoryManager story = RequireStory();
            DialogLogManager log = LogOf(story);
            if (!log.IsLogOpened)
            {
                log.OnClickDialogLogButton(null);
            }
            var lines = new List<object>();
            foreach (CharacterDialogLogData d in log.dialogDataList)
            {
                if (!d.isDialog)
                {
                    // A choice the player made (DialogLogManager.AddExtraLog), shown as a coloured line.
                    lines.Add(new JsonObject { { "text", StateReader.Clean(d.extratext) }, { "choice", true } });
                    continue;
                }
                var line = new JsonObject();
                // CharacterDialogLog.Init shows no name for a monologue.
                if (d.dialog.Teller != "Monologue")
                {
                    line["speaker"] = StateReader.Clean(d.dialog.Teller);
                    if (!string.IsNullOrEmpty(d.dialog.Title))
                    {
                        line["speaker_title"] = StateReader.Clean(d.dialog.Title);
                    }
                }
                line["text"] = StateReader.Clean(d.dialog.Content);
                lines.Add(line);
            }
            return new JsonObject { { "lines", lines }, { "next", "The story waits while the log is open; close_story_log closes it." } };
        }

        public static JsonObject CloseStoryLog()
        {
            StoryScene.StoryManager story = RequireStory();
            DialogLogManager log = LogOf(story);
            if (!log.IsLogOpened)
            {
                throw new ToolException("The conversation log isn't open.");
            }
            log.OnClickExitButton();
            return new JsonObject { { "closed", true } };
        }
    }
}

using System;
using System.Collections.Generic;
using HarmonyLib;
using RuinaMCP.Mcp;
using TMPro;
using UI;
using UI.Title;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The screens that every playthrough passes through: the title menu, the game's confirmation and alarm
    /// popup, reception setup and the reception results. Each tool reads what its screen shows and presses that
    /// screen's own buttons, so the game's checks and refusals apply unchanged.
    /// </summary>
    internal static class Flow
    {
        // ---------- title screen ----------

        private static readonly TitleActionType[] TitleOrder =
        {
            TitleActionType.New_Game, TitleActionType.Continue, TitleActionType.Setting, TitleActionType.Credit, TitleActionType.Exit,
        };

        /// <summary>The title menu's buttons, named as the game names them when one is hovered.</summary>
        public static List<object> TitleMenu()
        {
            var options = new List<object>();
            bool saveExists = GlobalGameManager.Instance.CheckSaveData(1);
            foreach (TitleActionType type in TitleOrder)
            {
                var entry = new JsonObject { { "option", TitleOptionName(type) }, { "label", TitleButtonLabel(type) } };
                // The game greys Continue out with no save (UITitleController sets it Disabled) and shows no reason.
                if (type == TitleActionType.Continue && !saveExists)
                {
                    entry["available"] = false;
                }
                options.Add(entry);
            }
            return options;
        }

        /// <summary>
        /// UITitleController.OnClickActionButton ignores clicks while the opening plays, for 0.5 s after the menu
        /// appears (isStartBlockButton, BlockButtonStateProcess) and while the platform layer is busy.
        /// </summary>
        public static bool TitleBlocked()
        {
            UITitleController title = UITitleController.Controller;
            return title != null && (GameAccess.OpeningPlaying() || title.isStartBlockButton || PlatformManager.Instance.IsProccessing);
        }

        public static JsonObject ChooseTitleOption(string option)
        {
            if (GameAccess.SceneName() != "title" || UITitleController.Controller == null)
            {
                throw new ToolException("The title screen isn't open.");
            }
            TitleActionType type = option == "continue" ? TitleActionType.Continue
                : option == "settings" ? TitleActionType.Setting
                : option == "credits" ? TitleActionType.Credit
                : option == "exit" ? TitleActionType.Exit
                : TitleActionType.New_Game;
            bool saveExists = GlobalGameManager.Instance.CheckSaveData(1);
            if (type == TitleActionType.Continue && !saveExists)
            {
                throw new ToolException("Continue is greyed out; the game doesn't respond to it.");
            }
            UITitleController title = UITitleController.Controller;
            if (TitleBlocked())
            {
                throw new ToolException("The title menu isn't taking input yet. Call wait_for_input, then try again.");
            }
            title.OnSelectButton(type);
            title.OnClickActionButton(type);
            var result = new JsonObject { { "chose", TitleOptionName(type) } };
            if (type == TitleActionType.New_Game && saveExists)
            {
                result["next"] = "The game asks for confirmation in a popup (see 'popup' in get_game_state; answer it with answer_popup).";
            }
            else if (type == TitleActionType.Setting)
            {
                result["next"] = "The options window opens ('overlay'): get_screen, then click, set_value for the volume bars; its Confirm and Exit button closes it.";
            }
            else if (type == TitleActionType.Exit)
            {
                result["next"] = "The game closes (Application.Quit), and this server with it.";
            }
            else if (type == TitleActionType.Credit)
            {
                result["next"] = "The credits roll ('overlay': credits). escape asks in a popup whether to skip them; answer_popup yes leaves.";
            }
            else
            {
                result["next"] = "Call wait_for_input.";
            }
            return result;
        }

        /// <summary>The name the game shows for a title button (it shows it only while the button is hovered).</summary>
        public static string TitleButtonLabel(TitleActionType type)
        {
            return StateReader.Clean(TextDataModel.GetText(TitleTextKey(type)));
        }

        private static string TitleOptionName(TitleActionType type)
        {
            switch (type)
            {
                case TitleActionType.New_Game:
                    return "new_game";
                case TitleActionType.Continue:
                    return "continue";
                case TitleActionType.Setting:
                    return "settings";
                case TitleActionType.Credit:
                    return "credits";
                default:
                    return "exit";
            }
        }

        private static string TitleTextKey(TitleActionType type)
        {
            switch (type)
            {
                case TitleActionType.New_Game:
                    return "ui_title_newgame";
                case TitleActionType.Continue:
                    return "ui_title_continue";
                case TitleActionType.Setting:
                    return "ui_title_setting";
                case TitleActionType.Credit:
                    return "ui_title_credit";
                default:
                    return "ui_title_exit";
            }
        }

        // ---------- the alarm popup ----------

        private static readonly AccessTools.FieldRef<UIAlarmPopup, GameObject> PopupNormal = AccessTools.FieldRefAccess<UIAlarmPopup, GameObject>("ob_normal");
        private static readonly AccessTools.FieldRef<UIAlarmPopup, GameObject> PopupBlue = AccessTools.FieldRefAccess<UIAlarmPopup, GameObject>("ob_blue");
        private static readonly AccessTools.FieldRef<UIAlarmPopup, GameObject> PopupReward = AccessTools.FieldRefAccess<UIAlarmPopup, GameObject>("ob_Reward");
        private static readonly AccessTools.FieldRef<UIAlarmPopup, TextMeshProUGUI> PopupText = AccessTools.FieldRefAccess<UIAlarmPopup, TextMeshProUGUI>("txt_alarm");
        private static readonly AccessTools.FieldRef<UIAlarmPopup, TextMeshProUGUI> PopupBlueText = AccessTools.FieldRefAccess<UIAlarmPopup, TextMeshProUGUI>("txt_alarmForBlue");
        private static readonly AccessTools.FieldRef<UIAlarmPopup, TextMeshProUGUI> PopupRewardText = AccessTools.FieldRefAccess<UIAlarmPopup, TextMeshProUGUI>("txt_rewardAlarm");
        private static readonly AccessTools.FieldRef<UIAlarmPopup, UIRewardAlarmCardList> PopupRewardCards = AccessTools.FieldRefAccess<UIAlarmPopup, UIRewardAlarmCardList>("rewardCardList");
        private static readonly AccessTools.FieldRef<UIRewardAlarmCardList, List<FinalRewardCardInfo>> RewardCardEntries = AccessTools.FieldRefAccess<UIRewardAlarmCardList, List<FinalRewardCardInfo>>("rewardList");
        private static readonly AccessTools.FieldRef<UIAlarmPopup, List<GameObject>> PopupButtonRoots = AccessTools.FieldRefAccess<UIAlarmPopup, List<GameObject>>("ButtonRoots");

        public static bool PopupOpen()
        {
            return AlarmOpen() || ModLog() != null;
        }

        /// <summary>The open popup's root object, or null.</summary>
        public static Transform PopupRoot()
        {
            if (AlarmOpen())
            {
                return UIAlarmPopup.instance.transform;
            }
            UIModLogViewer log = ModLog();
            return log != null ? log.transform : null;
        }

        private static bool AlarmOpen()
        {
            return UIAlarmPopup.instance != null && UIAlarmPopup.instance.IsOpened();
        }

        /// <summary>
        /// The mod loader's "Error Log" popup (EntryScene.CheckModError), if it's open. It comes up at launch, while
        /// the scene still reads as loading, and the game waits on its OK button before the opening plays.
        /// </summary>
        private static UIModLogViewer ModLog()
        {
            UIModLogViewer log = SceneObjects.First<UIModLogViewer>();
            return log != null && log.IsOpened() ? log : null;
        }

        // ---------- game windows over the screen (Esc menu, Options, Manual, credits) ----------

        /// <summary>
        /// Which of the game's own windows (UIPopupWindowManager) is open over the screen, or null. While one is
        /// open the screen underneath takes no input, so its tools don't apply.
        /// </summary>
        public static string Overlay()
        {
            return OverlayRoot(out string name) != null ? name : null;
        }

        /// <summary>The open window's root object (see Overlay), or null.</summary>
        public static Transform OverlayRoot(out string name)
        {
            name = null;
            StoryScene.StoryManager story = InputActions.ActiveStory();
            DialogLogManager log = story != null ? StoryLog(story) : null;
            if (log != null && log.IsLogOpened)
            {
                name = "conversation_log";
                return log.transform;
            }
            // The key page screen's Passive Attribution editor is a popup of its own; the librarian screen's tools
            // don't reach under it.
            UIPassiveSuccessionPopup attribution = SceneObjects.First<UIPassiveSuccessionPopup>();
            if (attribution != null && attribution.IsOpened())
            {
                name = "passive_attribution";
                return attribution.transform;
            }
            // Customize Librarian (from the Librarian Info tab) is another popup of its own.
            UICustomizePopup customize = UICustomizePopup.Instance;
            if (customize != null && customize.IsOpened())
            {
                name = "customize_librarian";
                return customize.transform;
            }
            UIPopupWindowManager manager = SceneObjects.Singleton<UIPopupWindowManager>();
            if (manager == null)
            {
                return null;
            }
            if (manager.endingCreditPopup != null && manager.endingCreditPopup.isActiveAndEnabled)
            {
                name = "credits";
                return manager.endingCreditPopup.transform;
            }
            if (manager.popupPanels == null)
            {
                return null;
            }
            for (int i = 0; i < manager.popupPanels.Count; i++)
            {
                UIPopup panel = manager.popupPanels[i];
                if (panel != null && panel.IsOpened())
                {
                    name = OverlayName((UIPopupType)i);
                    return panel.transform;
                }
            }
            return null;
        }

        // StoryManager.dialogLogManager: the story's conversation log ("Convo Log"), opened from its dialog button.
        private static readonly AccessTools.FieldRef<StoryScene.StoryManager, DialogLogManager> StoryLog =
            AccessTools.FieldRefAccess<StoryScene.StoryManager, DialogLogManager>("dialogLogManager");

        private static string OverlayName(UIPopupType type)
        {
            switch (type)
            {
                case UIPopupType.Esc:
                    return "menu";
                case UIPopupType.Option:
                    return "options";
                default:
                    return "manual";
            }
        }

        /// <summary>
        /// The alarm popup's text and buttons. It has three layouts (UIAlarmPopup.SetAlarmText,
        /// SetAlarmTextForBlue, SetRewardAlarm). The plain one shows OK, or Yes and No, by which button row is
        /// active; ButtonNumberType isn't reliable, since SetAlarmText(string) leaves it from the previous popup.
        /// </summary>
        public static JsonObject Popup()
        {
            UIAlarmPopup popup = UIAlarmPopup.instance;
            if (!AlarmOpen())
            {
                UIModLogViewer log = ModLog();
                if (log == null)
                {
                    return null;
                }
                string logText = log.prevText != null ? log.prevText.text : "";
                return new JsonObject { { "text", "Error Log: " + StateReader.Clean(logText) }, { "buttons", new List<object> { "ok" } } };
            }
            string text;
            List<object> buttons;
            if (PopupReward(popup) != null && PopupReward(popup).activeSelf)
            {
                text = PopupRewardText(popup)?.text;
                buttons = new List<object> { "ok" };
                // The reward popup's cards (UIRewardAlarmCardList.SetData merges repeats of a page).
                var cards = new List<object>();
                UIRewardAlarmCardList list = PopupRewardCards(popup);
                foreach (FinalRewardCardInfo reward in (list != null ? RewardCardEntries(list) : null) ?? new List<FinalRewardCardInfo>())
                {
                    LOR_DiceSystem.DiceCardXmlInfo xml = ItemXmlDataList.instance.GetCardItem(reward.id, false);
                    if (xml != null)
                    {
                        JsonObject card = StateReader.CardXmlJson(xml);
                        card["count"] = reward.num;
                        cards.Add(card);
                    }
                }
                return new JsonObject { { "text", StateReader.Clean(text ?? "") }, { "buttons", buttons }, { "reward_pages", cards } };
            }
            else if (PopupBlue(popup) != null && PopupBlue(popup).activeSelf)
            {
                text = PopupBlueText(popup)?.text;
                buttons = new List<object> { "yes", "no" };
            }
            else
            {
                text = PopupText(popup)?.text;
                List<GameObject> rows = PopupButtonRoots(popup);
                bool yesNo = rows != null && rows.Count > (int)UIAlarmButtonType.YesNo && rows[(int)UIAlarmButtonType.YesNo].activeSelf;
                buttons = yesNo ? new List<object> { "yes", "no" } : new List<object> { "ok" };
            }
            return new JsonObject { { "text", StateReader.Clean(text ?? "") }, { "buttons", buttons } };
        }

        public static JsonObject AnswerPopup(string button)
        {
            JsonObject shown = Popup() ?? throw new ToolException("No popup is open.");
            var buttons = (List<object>)shown["buttons"];
            if (!buttons.Contains(button))
            {
                throw new ToolException("This popup's buttons are: " + string.Join(", ", buttons.ConvertAll(b => (string)b).ToArray()) + ".");
            }
            if (!AlarmOpen())
            {
                // The Error Log's OK button closes it, and closing runs the game's callback (on to the title).
                ModLog()?.Close();
                return new JsonObject { { "pressed", button }, { "popup_text", shown["text"] } };
            }
            UIAlarmPopup popup = UIAlarmPopup.instance;
            if (PopupReward(popup) != null && PopupReward(popup).activeSelf)
            {
                popup.ConfirmTwistedRewardAlarm();
            }
            else if (button == "yes")
            {
                popup.OnYesButton();
            }
            else if (button == "no")
            {
                popup.OnNoButton();
            }
            else
            {
                popup.ButtonClose();
            }
            return new JsonObject { { "pressed", button }, { "popup_text", shown["text"] } };
        }

        // ---------- reception setup ----------

        private static readonly AccessTools.FieldRef<UIBattleSettingPanel, List<UISephirahButton>> SetupFloorButtons =
            AccessTools.FieldRefAccess<UIBattleSettingPanel, List<UISephirahButton>>("SephirahButtons");
        private static readonly AccessTools.FieldRef<UICharacterSlot, bool> SlotToggleActive = AccessTools.FieldRefAccess<UICharacterSlot, bool>("isToggleActive");

        internal static UIBattleSettingPanel RequireSetup()
        {
            UI.UIController ui = UI.UIController.Instance;
            if (GameAccess.SceneName() != "library" || ui == null || ui.CurrentUIPhase != UIPhase.BattleSetting
                || !(ui.GetUIPanel(UIPanelType.BattleSetting) is UIBattleSettingPanel panel))
            {
                throw new ToolException("The reception setup screen isn't open.");
            }
            if (Singleton<StageController>.Instance.GetStageModel() == null || Singleton<StageController>.Instance.GetCurrentWaveModel() == null)
            {
                throw new ToolException("Reception setup is still loading. Call wait_for_input.");
            }
            return panel;
        }

        /// <summary>
        /// What the setup screen shows besides the guests: the act in progress, how many floors the reception
        /// allows, the floor buttons (UIBattleSettingPanel.SetCurrentSephirahButton), the floor being set up and
        /// its librarians with their participation toggles (SetToggles, SetAvailibleText).
        /// </summary>
        public static void AddSetup(JsonObject reception)
        {
            UI.UIController ui = UI.UIController.Instance;
            if (!(ui?.GetUIPanel(UIPanelType.BattleSetting) is UIBattleSettingPanel panel))
            {
                return;
            }
            StageController stage = Singleton<StageController>.Instance;
            StageModel model = stage.GetStageModel();
            StageWaveModel wave = stage.GetCurrentWaveModel();
            if (model == null || wave == null)
            {
                return;
            }
            reception["act"] = stage.CurrentWave + "/" + model.WaveCount;
            reception["floors_allowed"] = model.ClassInfo.floorNum;
            var floors = new List<object>();
            foreach (UISephirahButton button in SetupFloorButtons(panel) ?? new List<UISephirahButton>())
            {
                if (button == null || button.State == UISephirahButton.ButtonState.Close)
                {
                    continue;
                }
                var entry = new JsonObject { { "floor", button.sephirahType.ToString() }, { "state", FloorButtonState(button.State) } };
                if (panel.currentSephirahButton == button)
                {
                    entry["selected"] = true;
                }
                floors.Add(entry);
            }
            reception["floors"] = floors;

            LibraryFloorModel floor = LibraryModel.Instance.GetFloor(ui.CurrentSephirah);
            bool everyone = model.ClassInfo.stageType == StageType.Creature;
            var librarians = new List<object>();
            int chosen = 0;
            foreach (UICharacterSlot slot in panel.currentAvailbleUnitslots)
            {
                if (slot == null || slot._unitData == null)
                {
                    continue;
                }
                bool selected = slot.IsToggleSelected;
                var entry = new JsonObject
                {
                    { "slot", ReceptionSlot(floor, slot._unitData) },
                    { "name", slot._unitData.name },
                    { "selected", selected },
                };
                if (!everyone && !SlotToggleActive(slot))
                {
                    entry["locked"] = true;
                }
                chosen += selected ? 1 : 0;
                librarians.Add(entry);
            }
            // The screen also shows librarians who can't take part: padlocked in this act (UnitDataModel.IsLockUnit, e.g.
            // all but the patron librarian in Olivier's reception) or fallen earlier in the reception
            // (UICharacterList.InitUnitListFromBattleData leaves both out of currentAvailbleUnitslots).
            StageLibraryFloorModel shownFloor = stage.GetCurrentStageFloorModel();
            foreach (UnitBattleDataModel data in shownFloor?.GetUnitBattleDataList() ?? new List<UnitBattleDataModel>())
            {
                if (data?.unitData == null || panel.currentAvailbleUnitslots.Exists(sl => sl != null && sl._unitData == data.unitData))
                {
                    continue;
                }
                var entry = new JsonObject
                {
                    { "slot", ReceptionSlot(floor, data.unitData) },
                    { "name", data.unitData.name },
                    { "selected", false },
                };
                entry[data.unitData.IsLockUnit() ? "locked" : "dead"] = true;
                librarians.Add(entry);
            }
            reception["librarians"] = librarians;
            if (everyone)
            {
                // Abnormality battles take the whole floor, but Keter's Realization takes only as many as each stage
                // allows (StageController.InitStageForKeterCompleteOpen), so 'selected' says who goes.
                reception["librarians_note"] = "The game decides who takes part (those 'selected'); there is no choice here.";
            }
            else
            {
                reception["librarians_selected"] = chosen + "/" + wave.AvailableUnitNumber;
            }
        }

        private static int ReceptionSlot(LibraryFloorModel floor, UnitDataModel unit)
        {
            return floor == null ? -1 : unit == Library.PatronStandIn(floor) ? 0 : floor.GetUnitDataList().IndexOf(unit);
        }

        private static string FloorButtonState(UISephirahButton.ButtonState state)
        {
            switch (state)
            {
                case UISephirahButton.ButtonState.Open:
                    return "available";
                case UISephirahButton.ButtonState.Destroied:
                    return "fallen";
                case UISephirahButton.ButtonState.Occupied:
                    return "fallen_last_act";
                default:
                    return "unavailable";
            }
        }

        public static JsonObject ChooseReceptionFloor(string floorName)
        {
            UIBattleSettingPanel panel = RequireSetup();
            UISephirahButton button = (SetupFloorButtons(panel) ?? new List<UISephirahButton>()).Find(b => b != null
                && b.State != UISephirahButton.ButtonState.Close
                && string.Equals(b.sephirahType.ToString(), floorName, StringComparison.OrdinalIgnoreCase));
            if (button == null)
            {
                throw new ToolException("No floor named '" + floorName + "' on this screen; see library.reception.floors.");
            }
            if (panel.currentSephirahButton == button)
            {
                return new JsonObject { { "floor", button.sephirahType.ToString() }, { "changed", false } };
            }
            if (button.State != UISephirahButton.ButtonState.Open)
            {
                throw new ToolException("The " + button.sephirahType + " floor can't take this reception (" + FloorButtonState(button.State) + ").");
            }
            button.OnPointerClick(null);
            return new JsonObject { { "floor", button.sephirahType.ToString() }, { "changed", true } };
        }

        /// <summary>
        /// Sets which librarians take part by clicking their toggles (UICharacterSlot.OnClickToggle), so
        /// UIBattleSettingPanel.SelectedToggles keeps its limits: at least one, at most the act's number.
        /// </summary>
        public static JsonObject SetReceptionLibrarians(List<int> slots)
        {
            UIBattleSettingPanel panel = RequireSetup();
            StageController stage = Singleton<StageController>.Instance;
            if (stage.GetStageModel().ClassInfo.stageType == StageType.Creature)
            {
                throw new ToolException("Every librarian of the floor takes part in this reception; there is no choice to make.");
            }
            int max = stage.GetCurrentWaveModel().AvailableUnitNumber;
            LibraryFloorModel floor = LibraryModel.Instance.GetFloor(UI.UIController.Instance.CurrentSephirah);
            var bySlot = new Dictionary<int, UICharacterSlot>();
            foreach (UICharacterSlot s in panel.currentAvailbleUnitslots)
            {
                if (s != null && s._unitData != null && floor != null)
                {
                    bySlot[floor.GetUnitDataList().IndexOf(s._unitData)] = s;
                }
            }
            var wanted = new HashSet<int>(slots);
            if (wanted.Count < 1 || wanted.Count > max)
            {
                throw new ToolException("Choose 1 to " + max + " librarians for this act.");
            }
            foreach (int slot in wanted)
            {
                if (!bySlot.TryGetValue(slot, out UICharacterSlot s))
                {
                    UnitBattleDataModel shown = floor == null ? null : stage.GetCurrentStageFloorModel()?.GetUnitBattleDataList()
                        .Find(d => d?.unitData != null && ReceptionSlot(floor, d.unitData) == slot);
                    if (shown != null)
                    {
                        throw new ToolException(shown.unitData.name + " (slot " + slot + ") can't take part: "
                            + (shown.unitData.IsLockUnit() ? "padlocked in this act." : "fell earlier in this reception.") + " Nothing changed.");
                    }
                    throw new ToolException("Slot " + slot + " isn't in this floor's list; see library.reception.librarians.");
                }
                if (!SlotToggleActive(s))
                {
                    throw new ToolException(s._unitData.name + " (slot " + slot + ") can't take part.");
                }
            }
            if (max == 1)
            {
                // With one place, a click selects that librarian and clears the rest.
                UICharacterSlot only = bySlot[new List<int>(wanted)[0]];
                if (!only.IsToggleSelected)
                {
                    only.OnClickToggle();
                }
            }
            else
            {
                // The game refuses a select at the maximum and a deselect of the last one, so go round until each
                // toggle matches: a skipped click succeeds on a later pass once another toggle has changed.
                for (int pass = 0; pass < 3; pass++)
                {
                    foreach (KeyValuePair<int, UICharacterSlot> kv in bySlot)
                    {
                        bool want = wanted.Contains(kv.Key);
                        if (want == kv.Value.IsToggleSelected || !SlotToggleActive(kv.Value)
                            || (want && panel.GetAvailableMaxState()) || (!want && panel.GetAvailableOne()))
                        {
                            continue;
                        }
                        kv.Value.OnClickToggle();
                    }
                }
            }
            var selected = new List<object>();
            foreach (KeyValuePair<int, UICharacterSlot> kv in bySlot)
            {
                if (kv.Value.IsToggleSelected)
                {
                    selected.Add(kv.Key);
                }
            }
            return new JsonObject { { "selected_slots", selected }, { "of", max } };
        }

        public static JsonObject StartReception()
        {
            UIBattleSettingPanel panel = RequireSetup();
            if (panel.IsRunningTutorial())
            {
                throw new ToolException("A tutorial is running on this screen; follow it first (get_screen).");
            }
            if (panel.GetAddedBattleUnitValue() < 1 && Singleton<StageController>.Instance.GetStageModel().ClassInfo.stageType != StageType.Creature)
            {
                throw new ToolException("No librarian is selected; use set_reception_librarians.");
            }
            panel.OnClickBattleStart();
            return new JsonObject { { "started", true }, { "next", "The battle loads. Call wait_for_input." } };
        }

        // ---------- results ----------

        /// <summary>
        /// The result screen (UIBattleResultPanel): win or loss, the invitation books lost on a loss
        /// (UILoseBookPanel), the books obtained and the extra books (UIBattleResultLeftPanel.SetData), or the
        /// reward pages where a reception gives those instead (SetDataRewardCards), and for each floor that fought
        /// its librarians, who fell, and the Battle Symbols they gained (UIResultUnitSlot).
        /// </summary>
        public static JsonObject BattleResult()
        {
            UI.UIController ui = UI.UIController.Instance;
            if (!(ui?.GetUIPanel(UIPanelType.BattleResult) is UIBattleResultPanel panel) || panel.GetResultData() == null)
            {
                return null;
            }
            TestBattleResultData data = panel.GetResultData();
            var result = new JsonObject { { "won", data.iswin } };
            if (!data.iswin)
            {
                result["invitation_books_lost"] = BookNames(data.loseinvitationbooks);
            }
            if (data.rewardpageResult.Count > 0)
            {
                var pages = new List<object>();
                foreach (BookDropResult r in data.rewardpageResult)
                {
                    string name = r.itemType == DropItemType.Card
                        ? ItemXmlDataList.instance.GetCardItem(r.id, false)?.Name
                        : Singleton<BookXmlList>.Instance.GetData(r.id)?.Name;
                    pages.Add(new JsonObject { { "type", r.itemType == DropItemType.Card ? "combat_page" : "key_page" }, { "name", name ?? "?" } });
                }
                result["reward_pages"] = pages;
            }
            else
            {
                result["books_obtained"] = BookNames(data.rewardbookdatas.FindAll(d => !d.isaddedreward).ConvertAll(d => d.GetLorId()));
                result["extra_books_obtained"] = BookNames(data.rewardbookdatas.FindAll(d => d.isaddedreward).ConvertAll(d => d.GetLorId()));
            }
            var floors = new List<object>();
            foreach (SephirahType sep in data.sephirahOrder)
            {
                StageLibraryFloorModel floor = panel.GetFloor(sep);
                if (floor == null)
                {
                    continue;
                }
                var units = new List<object>();
                foreach (UnitBattleDataModel u in floor.GetUnitBattleDataList())
                {
                    var entry = new JsonObject { { "name", u.unitData.name } };
                    if (u.isDead)
                    {
                        entry["fell"] = true;
                    }
                    var symbols = new List<object>();
                    foreach (GiftModel gift in u.gainGifts)
                    {
                        if (gift.ClassInfo.Resource != "")
                        {
                            symbols.Add(gift.GetName());
                        }
                    }
                    // Always present: the screen says "No Battle Symbols gained" and draws the slot dimmed
                    // (UIResultUnitSlot.SetColor) when the list is empty.
                    entry["battle_symbols_gained"] = symbols;
                    units.Add(entry);
                }
                floors.Add(new JsonObject { { "floor", sep.ToString() }, { "librarians", units } });
            }
            result["floors"] = floors;
            return result;
        }

        private static List<object> BookNames(List<LorId> ids)
        {
            var counts = new Dictionary<string, int>();
            var order = new List<string>();
            foreach (LorId id in ids)
            {
                string name = Singleton<DropBookXmlList>.Instance.GetData(id, false)?.Name ?? GameAccess.IdText(id);
                if (!counts.ContainsKey(name))
                {
                    counts[name] = 0;
                    order.Add(name);
                }
                counts[name]++;
            }
            return order.ConvertAll(n => (object)new JsonObject { { "name", n }, { "count", counts[n] } });
        }

        public static JsonObject CloseBattleResult()
        {
            UI.UIController ui = UI.UIController.Instance;
            if (GameAccess.SceneName() != "library" || ui == null || ui.CurrentUIPhase != UIPhase.BattleResult
                || !(ui.GetUIPanel(UIPanelType.BattleResult) is UIBattleResultPanel panel))
            {
                throw new ToolException("The result screen isn't open.");
            }
            if (GameAccess.UiTransitioning())
            {
                throw new ToolException("The result screen is still opening. Call wait_for_input, then try again.");
            }
            panel.OnClickEndBattleButton();
            return new JsonObject { { "closed", true }, { "next", "Any closing story plays, then the library opens. Call wait_for_input." } };
        }
    }
}

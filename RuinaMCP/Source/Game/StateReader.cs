using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using HarmonyLib;
using LOR_DiceSystem;
using LOR_XML;
using RuinaMCP.Mcp;
using UI;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Builds the JSON snapshot an agent reads. Main thread only.
    ///
    /// It shows what a player could see, no more: no enemy hands, and enemy page details or targets are hidden
    /// when the stage hides them from the player (StageController.IsHideEnemyDiceAbilityInfo / IsVisibleEnemyTarget).
    /// </summary>
    internal static class StateReader
    {
        // TextMeshPro's rich text tags only: the game's own texts use angle brackets as quotes too ("<Physical>
        // damage", "<Paperback>"), which a strip-everything pattern would delete. A sprite keeps its name.
        private static readonly Regex RichText = new Regex(
            "</?(?:align|allcaps|alpha|b|br|color|cspace|font|font-weight|gradient|i|indent|line-height|line-indent|link|lowercase|margin|mark|mspace|nobr|noparse|page|pos|rotate|s|size|smallcaps|space|strikethrough|style|sub|sup|u|uppercase|voffset|width|material)(?:[=\\s][^>]*)?>|<#[0-9a-fA-F]{3,8}>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex SpriteTag = new Regex("<sprite[^>]*?name=\"?([^\">]+)\"?[^>]*>|<sprite[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// What the agent should do next, across the whole game. Battles have fine-grained states (see Awaiting);
        /// elsewhere it is "story" (dialogue: advance / skip_story), "ui" (any menu: get_screen + click, plus the
        /// library tools) or "busy" (loading, transitions, animations: wait_for_input).
        /// </summary>
        public static string CurrentAwaiting(out Awaiting battleAwaiting)
        {
            battleAwaiting = GameAccess.GetAwaiting();
            string scene = GameAccess.SceneName();
            StoryScene.StoryManager story = InputActions.ActiveStory();
            // An endgame stage's closing story opens over the battle scene while the stage is still ending
            // (StageController: UIController.OpenStory, not the battle's own BattleStoryUI), so the battle reads as
            // busy though the dialogue waits for a click.
            bool storyOverBattle = story != null
                && (battleAwaiting == Awaiting.Busy || (battleAwaiting == Awaiting.NotInBattle && scene == "battle"));
            if (battleAwaiting == Awaiting.StoryDialog && story != null
                && (GameAccess.StoryTyping(story) || GameAccess.StoryEffectPlaying(story)))
            {
                // The battle's own dialogue (BattleStoryUI) reads like a library story: busy while a line types
                // out or a scripted effect ignores clicks.
                return "busy";
            }
            if (battleAwaiting != Awaiting.NotInBattle && !storyOverBattle)
            {
                return AwaitingName(battleAwaiting);
            }
            if (scene == "battle" && !storyOverBattle)
            {
                // Battle scene up but no stage yet, or result banners after the stage was torn down.
                return InputActions.BattleEndBannerWaiting() ? "battle_over" : "busy";
            }
            if (story != null)
            {
                if (Flow.Overlay() != null || Flow.PopupOpen())
                {
                    // The conversation log or a popup (a story choice's confirmation) covers the dialogue; clicks go
                    // to it until it's left.
                    return "ui";
                }
                return GameAccess.StoryTyping(story) || GameAccess.StoryEffectPlaying(story) || GameWindows.StoryChoiceMade(story)
                    ? "busy"
                    : "story";
            }
            if (scene == "opening")
            {
                return "story";
            }
            if (Flow.PopupOpen())
            {
                // A popup can be up while the scene still reads as loading (the mod loader's Error Log at launch).
                return "ui";
            }
            if (scene == "loading" || scene == "unknown" || scene == "video")
            {
                return "busy";
            }
            if (InputActions.GachaPlaying() || GameAccess.UiTransitioning() || EndingLogoPlaying())
            {
                return "busy";
            }
            if (scene == "title" && Flow.TitleBlocked())
            {
                // The title menu ignores its buttons for a moment after it appears; choose_title_option would refuse.
                return "busy";
            }
            return "ui";
        }

        /// <summary>
        /// The ending logo after the final stage (UIEndingLogoPopup): it plays its animation and video by itself and
        /// takes no input, then opens the reward popup or the abnormality pages (CloseEndingCredit).
        /// </summary>
        private static bool EndingLogoPlaying()
        {
            UI.UIPopupWindowManager manager = SceneObjects.Singleton<UI.UIPopupWindowManager>();
            return manager != null && manager.endingLogoVideoPopup != null && manager.endingLogoVideoPopup.isActiveAndEnabled;
        }

        private const string UnreadableMessage =
            "The game is between states (loading or changing screens) and can't be read right now. Call wait_for_input.";

        private static string _lastSnapshotError;

        /// <summary>The state, or a clear tool error if it can't be read right now.</summary>
        public static JsonObject Snapshot()
        {
            return Snapshot(StateView.Full);
        }

        /// <summary>The state with only the parts the view asks for.</summary>
        public static JsonObject Snapshot(StateView view)
        {
            JsonObject state = TrySnapshot(view);
            if (state == null)
            {
                throw new ToolException(UnreadableMessage);
            }
            return state;
        }

        /// <summary>
        /// The state, or null if reading it failed. Some game objects are briefly half-built while scenes and screens
        /// change; the agent should wait that out, not see an internal exception. The exception still goes to
        /// Player.log (once per distinct message) so a real bug stays visible.
        /// </summary>
        public static JsonObject TrySnapshot(StateView view)
        {
            try
            {
                using (SceneObjects.Read())
                {
                    return BuildSnapshot(view);
                }
            }
            catch (ToolException)
            {
                throw;
            }
            catch (Exception e)
            {
                if (e.Message != _lastSnapshotError)
                {
                    _lastSnapshotError = e.Message;
                    UnityEngine.Debug.LogWarning(Initializer.LogPrefix + "State unreadable (reported to the agent as 'call wait_for_input'): " + e);
                }
                return null;
            }
        }

        private static JsonObject BuildSnapshot(StateView view)
        {
            string awaiting = CurrentAwaiting(out Awaiting battleAwaiting);
            string scene = GameAccess.SceneName();
            var state = new JsonObject
            {
                { "scene", scene },
                { "awaiting", awaiting },
                { "hint", TutorialHint() ?? Hint(awaiting, scene) },
                { "tools_now", ScreenGate.Allowed(ToolsFor(awaiting, scene)) },
            };
            JsonObject popup = Flow.Popup();
            if (popup != null)
            {
                state["popup"] = popup;
            }
            string overlay = Flow.Overlay();
            if (overlay != null)
            {
                state["overlay"] = overlay;
                if (overlay == "menu")
                {
                    state["menu"] = GameWindows.MenuButtons();
                }
            }
            if (scene == "title" && awaiting == "ui")
            {
                state["title_menu"] = Flow.TitleMenu();
            }
            JsonObject tutorial = Tutorials.Read();
            if (tutorial != null)
            {
                state["tutorial"] = tutorial;
            }
            JsonObject announcement = Announcements.Read();
            if (announcement != null)
            {
                state["announcement"] = announcement;
            }
            JsonObject opening = OpeningMovie.Read();
            if (opening != null)
            {
                state["opening"] = opening;
            }
            StoryScene.StoryManager story = InputActions.ActiveStory();
            if (story != null)
            {
                state["story"] = new JsonObject
                {
                    // StoryManager.SetDialog: txtCurName is the teller, txtCurDesc their title, txtCurDialog the line.
                    { "speaker", Clean(story.txtCurName != null ? story.txtCurName.text : "") },
                    { "speaker_title", Clean(story.txtCurDesc != null ? story.txtCurDesc.text : "") },
                    { "text", Clean(story.txtCurDialog != null ? story.txtCurDialog.text : "") },
                    { "still_typing", GameAccess.StoryTyping(story) },
                };
                List<object> effects = StoryTranscript.EffectsOnScreen(story);
                if (effects != null)
                {
                    ((JsonObject)state["story"])["effects"] = effects;
                }
                string identity = StoryTranscript.IdentityOnScreen(story);
                if (identity != null)
                {
                    ((JsonObject)state["story"])["speaker_identity"] = identity;
                }
                GameWindows.AddPlayback(story, (JsonObject)state["story"]);
                List<object> choices = GameWindows.StoryChoices(story);
                if (choices != null)
                {
                    ((JsonObject)state["story"])["choices"] = choices;
                }
                string place = story.txtCurPlace != null && story.txtCurPlace.isActiveAndEnabled ? Clean(story.txtCurPlace.text) : "";
                if (place.Length > 0)
                {
                    ((JsonObject)state["story"])["location"] = place;
                }
            }
            if (battleAwaiting != Awaiting.NotInBattle)
            {
                state["battle"] = BattleSnapshot(battleAwaiting, view);
            }
            else if (scene == "library" && overlay == null)
            {
                // With a game window open, the library screen underneath is covered and takes no input.
                state["library"] = LibrarySnapshot();
            }
            if (!view.Has(StateSections.Log))
            {
                // Not taken, so the entries stay new for the next state that includes the log.
                return state;
            }
            // Last, so entries are only marked as delivered once the rest of the state was read successfully.
            List<object> log = CombatLog.TakeNew(150, out bool truncated);
            if (log.Count > 0)
            {
                state["combat_log_since_last_state"] = log;
                if (truncated)
                {
                    state["combat_log_note"] = "Only the newest 150 entries are shown; get_combat_log has more.";
                }
            }
            return state;
        }

        public static string AwaitingName(Awaiting a)
        {
            switch (a)
            {
                case Awaiting.NotInBattle:
                    return "not_in_battle";
                case Awaiting.Busy:
                    return "busy";
                case Awaiting.RollSpeedDice:
                    return "roll_speed_dice";
                case Awaiting.AssignCards:
                    return "assign_cards";
                case Awaiting.EmotionCard:
                    return "choose_emotion_card";
                case Awaiting.EmotionTarget:
                    return "choose_emotion_target";
                case Awaiting.FloorEgo:
                    return "choose_floor_ego";
                case Awaiting.StoryDialog:
                    return "story";
                case Awaiting.Popup:
                    return "ui";
                case Awaiting.BattleOver:
                    return "battle_over";
                default:
                    return a.ToString();
            }
        }

        /// <summary>A tutorial or announcement covers whatever the screen's own hint would say.</summary>
        private static string TutorialHint()
        {
            if (Flow.PopupOpen())
            {
                return null;
            }
            if (Announcements.Open())
            {
                return "An announcement covers the screen: read 'announcement'; advance moves it on.";
            }
            if (Tutorials.ActivePanel() != null)
            {
                return "A tutorial panel covers the screen: read 'tutorial' (its text is in 'hints'); continue_tutorial shows its next step.";
            }
            if (Manual.TutorialPage() != null)
            {
                return "The game shows a manual page as a tutorial: read 'tutorial.manual_page'; continue_tutorial turns it.";
            }
            string step = Tutorials.BattleStep();
            if (step != null)
            {
                return "Battle tutorial: " + step;
            }
            return null;
        }

        private static string Hint(string awaiting, string scene)
        {
            string hint = BaseHint(awaiting, scene);
            // A tutorial's pointer boxes don't block anything; mention them so they're read.
            return Tutorials.HasHints() ? hint + " A tutorial reminder is shown in 'tutorial.hints'; it needs no click." : hint;
        }

        private static string BaseHint(string awaiting, string scene)
        {
            switch (awaiting)
            {
                case "busy":
                    return "The game is animating, loading or typing text. Call wait_for_input.";
                case "roll_speed_dice":
                    return "Call roll_speed_dice.";
                case "assign_cards":
                    return "Use play_card / remove_card / auto_assign_cards / clear_all_cards; start_combat when done.";
                case "choose_emotion_card":
                    return "Pick one of battle.choice.options with choose_emotion_card.";
                case "choose_emotion_target":
                    return "Pick a librarian with choose_emotion_target.";
                case "choose_floor_ego":
                    return "Pick one of battle.choice.options with choose_floor_ego.";
                case "story":
                    if (scene == "opening")
                    {
                        return "The opening movie is playing; 'opening.lyric' is the line of the song shown now. watch_opening plays it to the end and returns all its lyrics; advance or skip_story skips it to the title menu.";
                    }
                    if (Flow.Overlay() == "conversation_log")
                    {
                        return "The conversation log is open; the story waits. close_story_log closes it.";
                    }
                    if (GameWindows.StoryChoices(InputActions.ActiveStory()) != null)
                    {
                        return "The story asks for a choice: see story.choices, then choose_story_option (it asks to confirm in a popup).";
                    }
                    return "Dialogue. Read 'story', then advance (next line), fast_forward_story (plays the rest of the segment and returns all its lines at once) or skip_story. set_story_playback turns auto-play or fast-forward on; open_story_log shows the lines so far.";
                case "battle_over":
                    return "Call advance.";
                default:
                    if (Flow.PopupOpen())
                    {
                        return "A popup is open: read 'popup' and answer it with answer_popup.";
                    }
                    if (Flow.Overlay() == "manual")
                    {
                        return "The game manual is open: get_manual lists its topics and reads them; close_manual closes it.";
                    }
                    if (PassiveAttribution.OpenWindow() != null)
                    {
                        return "The Passive Attribution window is open: get_passive_attribution, attribution_toggle_book, attribution_toggle_passive, attribution_remove_passive; attribution_close applies or cancels.";
                    }
                    if (Flow.Overlay() == "options")
                    {
                        return "The Options window is open: get_options, set_options; close_options (the game's Confirm and Exit) applies the settings and closes it. escape doesn't close it.";
                    }
                    if (Flow.Overlay() == "conversation_log")
                    {
                        return "The story's conversation log is open; the story waits. close_story_log closes it.";
                    }
                    if (Flow.Overlay() == "menu")
                    {
                        return "The game menu is open: see 'menu' and pick with choose_menu_option (resume closes it).";
                    }
                    if (Flow.Overlay() == "credits")
                    {
                        return "The credits are rolling. escape asks in a popup whether to skip them (answer_popup yes).";
                    }
                    if (Flow.Overlay() == "customize_librarian")
                    {
                        return "Customize Librarian is open: get_screen, click, and type_text for the name field. Its save or cancel button closes it (cancel asks in a popup).";
                    }
                    if (Flow.Overlay() != null)
                    {
                        return "A game window ('overlay') is open over the screen: get_screen + click; escape closes it. The screen underneath takes no input until it's closed.";
                    }
                    if (scene == "title")
                    {
                        return "The title menu: see 'title_menu'; pick with choose_title_option.";
                    }
                    if (scene == "battle")
                    {
                        return "Something is open over the battle: get_screen + click.";
                    }
                    return "get_screen + click. On library screens the library tools in tools_now also work.";
            }
        }

        private static List<object> ToolsFor(string awaiting, string scene)
        {
            var tools = new List<object> { "get_game_state", "get_screen", "take_screenshot" };
            if (ImageStore.Any)
            {
                tools.Add("get_image");
            }
            if (scene == "battle")
            {
                tools.AddRange(new object[] { "get_combat_log", "set_quick_mode" });
            }
            switch (awaiting)
            {
                case "roll_speed_dice":
                    tools.Add("roll_speed_dice");
                    break;
                case "assign_cards":
                    tools.AddRange(new object[] { "play_card", "remove_card", "switch_clash_target", "auto_assign_cards", "clear_all_cards", "start_combat", "get_keypage_appearance" });
                    break;
                case "choose_emotion_card":
                    tools.Add("choose_emotion_card");
                    break;
                case "choose_emotion_target":
                    tools.Add("choose_emotion_target");
                    break;
                case "choose_floor_ego":
                    tools.Add("choose_floor_ego");
                    break;
                case "story":
                    if (scene == "opening")
                    {
                        // The opening movie isn't a story segment: it has no log, playback settings or transcript.
                        tools.AddRange(new object[] { "advance", "watch_opening", "skip_story" });
                    }
                    else if (Flow.Overlay() == "conversation_log")
                    {
                        tools.Add("close_story_log");
                    }
                    else if (GameWindows.StoryChoices(InputActions.ActiveStory()) != null)
                    {
                        tools.Add("choose_story_option");
                    }
                    else
                    {
                        tools.AddRange(new object[] { "advance", "fast_forward_story", "skip_story", "set_story_playback", "open_story_log" });
                    }
                    tools.Add("click");
                    break;
                case "battle_over":
                    tools.AddRange(new object[] { "advance", "click" });
                    break;
                case "ui":
                    tools.AddRange(new object[] { "click", "click_at", "hover", "scroll", "right_click", "back", "escape", "set_value", "type_text" });
                    if (scene != "title")
                    {
                        tools.Add("open_manual");
                    }
                    if (Flow.PopupOpen())
                    {
                        // The popup covers the screen; nothing under it takes input until it's answered.
                        tools.Add("answer_popup");
                        break;
                    }
                    if (Flow.Overlay() != null)
                    {
                        // A game window (menu, options, manual) covers the screen the same way.
                        if (PassiveAttribution.OpenWindow() != null)
                        {
                            tools.AddRange(new object[] { "get_passive_attribution", "attribution_toggle_book", "attribution_toggle_passive", "attribution_remove_passive", "attribution_close", "set_attribution_filters" });
                        }
                        if (Customization.OpenPopup() != null)
                        {
                            tools.AddRange(new object[] { "get_customization", "set_customization", "close_customization" });
                        }
                        if (Flow.Overlay() == "manual")
                        {
                            tools.AddRange(new object[] { "get_manual", "close_manual" });
                        }
                        if (Flow.Overlay() == "menu")
                        {
                            tools.Add("choose_menu_option");
                        }
                        if (Flow.Overlay() == "conversation_log")
                        {
                            tools.Add("close_story_log");
                        }
                        if (Flow.Overlay() == "options")
                        {
                            tools.AddRange(new object[] { "get_options", "set_options", "close_options" });
                        }
                        break;
                    }
                    if (scene == "title")
                    {
                        tools.Add("choose_title_option");
                    }
                    if (scene == "library")
                    {
                        // Each library tool stands for what one screen shows or a button on it, so it's offered
                        // only while that screen is open.
                        if (Library.OverviewScreenOpen())
                        {
                            tools.Add("get_library");
                        }
                        if (Library.LibrarianScreenOpen())
                        {
                            tools.AddRange(new object[] { "get_librarian", "get_key_page" });
                        }
                        if (Library.LibrarianFiguresOpen())
                        {
                            tools.Add("get_librarian_appearance");
                        }
                        if (Library.InventoryKindsOpen().Count > 0)
                        {
                            tools.Add("get_inventory");
                        }
                        if (Library.ReceptionsScreenOpen())
                        {
                            tools.Add("get_receptions");
                        }
                        UI.UIController ui = UI.UIController.Instance;
                        if (ui != null && ui.CurrentUIPhase == UI.UIPhase.Invitation)
                        {
                            tools.Add("send_invitation");
                            tools.Add("play_chapter_story");
                        }
                        if (ui != null && (ui.CurrentUIPhase == UI.UIPhase.Sephirah || ui.CurrentUIPhase == UI.UIPhase.Sepiroth)
                            && LibraryModel.Instance.PlayHistory.Start_TheBlueReverberationPrimaryBattle == 1)
                        {
                            tools.Add("start_ensemble_battle");
                        }
                        else if (ui != null && (ui.CurrentUIPhase == UI.UIPhase.Sephirah || ui.CurrentUIPhase == UI.UIPhase.Sepiroth))
                        {
                            tools.Add("start_abnormality_battle");
                            if (LibraryModel.Instance.PlayHistory.Start_EndContents == 0)
                            {
                                tools.Add("start_small_story");
                            }
                            if (LibraryModel.Instance.PlayHistory.Start_EndContents >= 1 || LibraryModel.Instance.IsBlueClearMidway())
                            {
                                tools.Add("start_endgame_battle");
                            }
                        }
                        if (ui != null && ui.CurrentUIPhase == UI.UIPhase.Sephirah && LibraryModel.Instance.PlayHistory.Start_EndContents >= 1)
                        {
                            tools.Add("forfeit_endgame_reception");
                            // The floor reset button belongs to the Ensemble only (UIFloorPanel: BluePrimary battles).
                            if (LibraryModel.Instance.GetEndContentState() == UIEndContentsState.BluePrimary)
                            {
                                tools.Add("replay_ensemble_floor");
                            }
                        }
                        if (ui != null && ui.CurrentUIPhase == UI.UIPhase.FloorFeedingBookFixed)
                        {
                            // The result screen covers the burning screen until Confirm closes it.
                            tools.AddRange(Library.BurnResult() != null
                                ? new object[] { "close_burn_result" }
                                : new object[] { "get_book_rewards", "reset_book_rewards", "burn_books" });
                        }
                        if (ReceptionSetup.ListShown())
                        {
                            tools.Add("select_librarian");
                        }
                        if (UI.UIController.Instance != null && UI.UIController.Instance.CurrentUIPhase == UI.UIPhase.BattleSetting)
                        {
                            tools.AddRange(new object[] { "set_reception_view", "open_reception_editor" });
                        }
                        if (Credenza.OpenPanel() != null)
                        {
                            tools.AddRange(new object[] { "get_credenza", "set_credenza_tab", "start_rematch", "play_credenza_story", "read_book_story" });
                        }
                        UILibrarianAppearanceInfoPanel infoPanel = BattleSymbols.OpenPanel();
                        if (infoPanel != null)
                        {
                            tools.AddRange(new object[] { "get_battle_symbols", "equip_battle_symbol", "unequip_battle_symbol", "show_battle_symbol" });
                            // Only while the Customize button is clickable (not greyed out).
                            if (Customization.ButtonClickable(infoPanel))
                            {
                                tools.Add("open_customization");
                            }
                        }
                        if (Library.KeyPageEditorOpen())
                        {
                            tools.AddRange(new object[] { "equip_key_page", "unequip_key_page", "empty_key_page_deck", "bookmark_key_page", "open_passive_attribution", "release_key_page_passives", "set_key_page_filters" });
                        }
                        if (Library.DeckEditorOpen())
                        {
                            tools.AddRange(new object[] { "get_combat_page", "set_page_filters", "add_to_deck", "remove_from_deck", "clear_deck", "unequip_key_page", "open_passive_attribution", "get_saved_decks", "save_deck", "load_saved_deck", "delete_saved_deck" });
                        }
                        if (ui != null && ui.CurrentUIPhase == UI.UIPhase.BattleSetting)
                        {
                            tools.AddRange(new object[] { "get_guest", "choose_reception_floor", "set_reception_librarians", "start_reception" });
                        }
                        if (ui != null && ui.CurrentUIPhase == UI.UIPhase.BattleResult)
                        {
                            tools.Add("close_battle_result");
                        }
                    }
                    break;
                default:
                    break;
            }
            if (Tutorials.ActivePanel() != null || Manual.TutorialPage() != null)
            {
                tools.Add("continue_tutorial");
            }
            if (Announcements.Open() && !tools.Contains("advance"))
            {
                tools.Add("advance");
            }
            tools.Add("wait_for_input");
            return tools;
        }

        private static JsonObject LibrarySnapshot()
        {
            var lib = new JsonObject();
            UI.UIController ui = UI.UIController.Instance;
            if (ui == null || !ui.gameObject.activeSelf)
            {
                return lib;
            }
            UI.UIPhase phase = ui.CurrentUIPhase;
            lib["screen"] = phase.ToString();
            if (ShowsFloor(phase))
            {
                lib["selected_floor"] = ui.CurrentSephirah.ToString();
            }
            lib["screen_hint"] = ScreenHint(phase);
            if (ui.CurrentUnit != null && (phase == UI.UIPhase.Librarian || phase == UI.UIPhase.Librarian_CardList
                || phase == UI.UIPhase.Main_ItemList || phase == UI.UIPhase.BattleSetting))
            {
                // The librarian the open screen shows, and the one the edit tools act on.
                UnitDataModel open = ui.CurrentUnit;
                int slot = LibraryModel.Instance.GetFloor(open.OwnerSephirah)?.GetUnitDataList().IndexOf(open) ?? -1;
                lib["open_librarian"] = new JsonObject { { "floor", open.OwnerSephirah.ToString() }, { "slot", slot }, { "name", open.name } };
            }
            if (Library.KeyPageEditorOpen() || Library.DeckEditorOpen())
            {
                lib["editing"] = Library.DeckEditorOpen() ? "combat_pages" : "key_page";
            }
            List<string> inventoryKinds = Library.InventoryKindsOpen();
            if (inventoryKinds.Count > 0)
            {
                lib["inventory_kinds"] = new List<object>(inventoryKinds);
            }
            if (phase == UI.UIPhase.BattleSetting)
            {
                JsonObject reception = ReceptionPreview();
                if (reception != null)
                {
                    Flow.AddSetup(reception);
                    lib["reception"] = reception;
                }
            }
            if (phase == UI.UIPhase.FloorFeedingBookFixed)
            {
                // The right-hand list of books queued with the screen's own buttons. burn_books burns its own list and
                // empties this one, as the game's burn does.
                lib["burn_list"] = Library.BurnList();
                JsonObject burnResult = Library.BurnResult();
                if (burnResult != null)
                {
                    lib["burn_result"] = burnResult;
                }
            }
            if (phase == UI.UIPhase.BattleResult)
            {
                JsonObject result = Flow.BattleResult();
                if (result != null)
                {
                    lib["battle_result"] = result;
                }
            }
            return lib;
        }

        /// <summary>
        /// Screens that show which floor is selected: a floor and its librarians, a librarian's screens, book
        /// burning (it burns on the selected floor) and reception setup (the floor being set up). The others
        /// (the floor overview, Invitation, the Credenza, results) show none, though the game still remembers one.
        /// </summary>
        private static bool ShowsFloor(UI.UIPhase phase)
        {
            switch (phase)
            {
                case UI.UIPhase.Sephirah:
                case UI.UIPhase.Librarian:
                case UI.UIPhase.Librarian_CardList:
                case UI.UIPhase.Main_ItemList:
                case UI.UIPhase.FloorFeedingBookFixed:
                case UI.UIPhase.BattleSetting:
                    return true;
                default:
                    return false;
            }
        }

        private static string ScreenHint(UI.UIPhase phase)
        {
            switch (phase)
            {
                case UI.UIPhase.Sephirah:
                case UI.UIPhase.Sepiroth:
                    return LibraryModel.Instance.PlayHistory.Start_TheBlueReverberationPrimaryBattle == 1
                        ? "Tools for this screen: get_library; inside the Reverberation Ensemble, start_ensemble_battle for a 'battle_ready' floor, "
                            + "and on a selected floor's panel forfeit_endgame_reception and replay_ensemble_floor."
                        : "Tools for this screen: get_library; start_abnormality_battle for a 'level_up_ready' floor (its next abnormality battle, or its Realization); "
                            + "start_small_story for a 'story_available' floor; "
                            + "after the Ensemble, start_endgame_battle for the 'battle_ready' endgame icon (after a midway stop, on a selected floor's panel).";
                case UI.UIPhase.Invitation:
                    return "Tools for this screen: get_receptions, get_inventory (kind=books), send_invitation (or the on-screen controls); "
                        + "play_chapter_story plays a chapter story from get_receptions' chapter_stories."
                        + (Singleton<StageClassInfoList>.Instance.IsSubscribeWorkshopInv()
                            ? " The Workshop toggle is shown: send_invitation workshop=true sends books as a Workshop mod's reception."
                            : "");
                case UI.UIPhase.BattleSetting:
                    return "'reception' shows the guests, the floors and the selected floor's librarians. Tools for this screen: "
                        + "get_guest, choose_reception_floor, set_reception_librarians, start_reception, get_librarian, get_key_page. While this "
                        + "screen's edit panel is open on its key page or combat page tab, get_inventory and equip_key_page or the "
                        + "deck tools work for 'open_librarian'.";
                case UI.UIPhase.BattleResult:
                    return "'battle_result' shows the outcome. close_battle_result returns to the library.";
                case UI.UIPhase.FloorFeedingBookFixed:
                    return Library.BurnResult() != null
                        ? "The burn result screen is open: 'burn_result' lists what was obtained. close_burn_result closes it."
                        : "Tools for this screen: get_inventory (kind=books), get_book_rewards, reset_book_rewards, burn_books.";
                case UI.UIPhase.Librarian:
                    return "Tools for this screen: get_library, get_librarian, get_key_page. Changing key pages or decks happens on their own screens (get_screen).";
                case UI.UIPhase.Librarian_CardList:
                    return "Tools for this screen: add_to_deck, remove_from_deck, clear_deck (for 'open_librarian'), get_inventory (kind=combat_pages), get_combat_page, set_page_filters, get_librarian, get_key_page.";
                case UI.UIPhase.Main_ItemList:
                    return "Tools for this screen: equip_key_page (for 'open_librarian'), get_inventory (kind=key_pages), get_key_page, get_librarian.";
                case UI.UIPhase.Story:
                    return "The Credenza. Tools for this screen: get_credenza, set_credenza_tab, start_rematch, play_credenza_story, read_book_story.";
                default:
                    return "";
            }
        }

        /// <summary>A guest the setup screen shows as ???: marked unknown, in a reception not yet cleared.</summary>
        public static bool GuestHidden(StageModel model, UnitDataModel guest)
        {
            return model.ClassInfo.currentState != StoryState.Clear && guest.isUnknownBattleSetting;
        }

        /// <summary>
        /// The reception being set up, as the setup screen shows it: its name and the guests of the act about to be
        /// fought (UIEnemyCharacterListPanel.SetEnemyWaveInBattleSetting). The screen shows no other act. A guest
        /// the game marks unknown shows as "???" until the reception has been cleared (UICharacterSlot.SetBattleCharacter).
        /// </summary>
        private static JsonObject ReceptionPreview()
        {
            StageModel model = GameAccess.Stage.GetStageModel();
            StageWaveModel wave = model != null ? GameAccess.Stage.GetCurrentWaveModel() : null;
            if (wave == null)
            {
                return null;
            }
            var guests = new List<object>();
            foreach (UnitBattleDataModel u in wave.UnitList)
            {
                if (u.unitData == null)
                {
                    continue;
                }
                bool unknown = GuestHidden(model, u.unitData);
                var guest = new JsonObject { { "index", guests.Count }, { "name", unknown ? "???" : u.unitData.name } };
                if (u.isDead)
                {
                    guest["dead"] = true;
                }
                guests.Add(guest);
            }
            // The acts view (UIBattleSettingWaveList.SetData): each act's librarian limit, cleared acts marked
            // done (IsUnavailable), the current one highlighted. It shows nothing else about later acts.
            var acts = new List<object>();
            for (int i = 0; i < model.waveList.Count; i++)
            {
                StageWaveModel act = model.waveList[i];
                string state = act.IsUnavailable() ? "cleared" : i == GameAccess.Stage.CurrentWave - 1 ? "current" : "upcoming";
                acts.Add(new JsonObject { { "act", i + 1 }, { "librarians_allowed", act.AvailableUnitNumber }, { "state", state } });
            }
            return new JsonObject
            {
                { "stage_id", GameAccess.IdText(model.ClassInfo.id) },
                { "name", Singleton<StageNameXmlList>.Instance.GetName(model.ClassInfo) },
                { "guests", guests },
                { "acts", acts },
            };
        }

        private static JsonObject BattleSnapshot(Awaiting awaiting, StateView view)
        {
            StageController stage = GameAccess.Stage;
            StageModel model = stage.GetStageModel();
            var battle = new JsonObject();
            if (view.Has(StateSections.Stage))
            {
                battle["stage_id"] = GameAccess.IdText(model.ClassInfo.id);
                battle["wave"] = stage.CurrentWave; // StageController.CurrentWave counts from 1
                battle["scene_number"] = stage.RoundTurn;
                battle["phase"] = stage.Phase.ToString();
                // The "Quick Mode : ON/OFF" toggle at the top left (RencounterManager.playAuto).
                battle["quick_mode"] = SceneObjects.Singleton<RencounterManager>() != null && SceneObjects.Singleton<RencounterManager>().playAuto;
            }
            if (view.Has(StateSections.Stage))
            {
                battle["map"] = BattleScenery.Map();
                battle["music"] = BattleScenery.Music();
            }
            // In every view, as are the end banner, the note and the open choice: they say what to do now.
            // The clock drawn while pages are assigned (The Price of Silence, the Time page); -1 for none.
            battle["time_left"] = TimedMechanics.TimeLeft();
            JsonObject endBanner = InputActions.EndBanner();
            if (endBanner != null)
            {
                battle["end_banner"] = endBanner;
            }
            if (awaiting == Awaiting.AssignCards && GameAccess.IsInputDelayActive())
            {
                battle["note"] = "start_combat waits out the game's 1.5s input delay after the dice roll";
            }

            StageLibraryFloorModel floor = stage.GetCurrentStageFloorModel();
            if (floor != null && view.Has(StateSections.Stage | StateSections.Hand))
            {
                var floorJson = new JsonObject();
                if (view.Has(StateSections.Stage))
                {
                    floorJson["sephirah"] = floor.Sephirah.ToString();
                    floorJson["emotion_level"] = floor.team.emotionLevel;
                }
                if (view.Has(StateSections.Hand))
                {
                    var egoPages = new List<object>();
                    foreach (BattleDiceCardModel c in Singleton<SpecialCardListModel>.Instance.GetHand())
                    {
                        JsonObject j = ForView(CardJson(c, null, true), view);
                        j["cooling_down"] = !Singleton<SpecialCardListModel>.Instance.ExistEgoCardHand(c);
                        egoPages.Add(j);
                    }
                    floorJson["floor_ego_pages"] = egoPages;
                }
                battle["floor"] = floorJson;
            }

            JsonObject choice = EmotionChoiceJson(awaiting);
            if (choice != null)
            {
                battle["choice"] = choice;
            }

            if (!view.Has(StateSections.Units | StateSections.Effects | StateSections.Hand | StateSections.Dice))
            {
                return battle;
            }
            Dictionary<string, List<object>> aims = view.Has(StateSections.Dice) ? AimedAt() : null;
            var librarians = new List<object>();
            foreach (BattleUnitModel u in BattleObjectManager.instance.GetList(Faction.Player))
            {
                librarians.Add(UnitJson(u, awaiting, view, aims));
            }
            var enemies = new List<object>();
            foreach (BattleUnitModel u in BattleObjectManager.instance.GetList(Faction.Enemy))
            {
                enemies.Add(UnitJson(u, awaiting, view, aims));
            }
            battle["librarians"] = librarians;
            battle["enemies"] = enemies;
            return battle;
        }

        private static JsonObject EmotionChoiceJson(Awaiting awaiting)
        {
            if (awaiting == Awaiting.EmotionCard)
            {
                var options = new List<object>();
                List<EmotionPassiveCardUI> candidates = GameAccess.GetEmotionCandidates();
                for (int i = 0; i < candidates.Count; i++)
                {
                    JsonObject o = EmotionCardJson(candidates[i].Card);
                    o["index"] = i;
                    options.Add(o);
                }
                return new JsonObject { { "kind", "abnormality_page" }, { "options", options } };
            }
            if (awaiting == Awaiting.FloorEgo)
            {
                var options = new List<object>();
                List<BattleDiceCardUI> candidates = GameAccess.GetEgoCandidates();
                for (int i = 0; i < candidates.Count; i++)
                {
                    DiceCardXmlInfo xml = ItemXmlDataList.instance.GetCardItem(candidates[i].EgoXmlData.CardId, false);
                    JsonObject o = xml != null ? CardXmlJson(xml) : new JsonObject();
                    o["index"] = i;
                    options.Add(o);
                }
                return new JsonObject { { "kind", "floor_ego_page" }, { "options", options } };
            }
            if (awaiting == Awaiting.EmotionTarget)
            {
                var targets = new List<object>();
                foreach (BattleUnitModel u in BattleObjectManager.instance.GetAliveList(Faction.Player))
                {
                    if (!u.IsExtinction())
                    {
                        targets.Add(u.id);
                    }
                }
                EmotionCardXmlInfo card = GameAccess.PendingEmotionCard();
                return new JsonObject
                {
                    { "kind", "abnormality_page_target" },
                    { "page", card != null ? EmotionCardJson(card) : null },
                    { "valid_librarian_ids", targets },
                };
            }
            return null;
        }

        internal static JsonObject EmotionCardJson(EmotionCardXmlInfo card)
        {
            AbnormalityCard text = Singleton<AbnormalityCardDescXmlList>.Instance.GetAbnormalityCard(card.Name);
            return new JsonObject
            {
                { "name", text != null ? Clean(text.cardName) : card.Name },
                { "abnormality", text != null ? Clean(text.abnormalityName) : "" },
                { "effect", text != null ? Clean(text.abilityDesc) : "" },
                // The page cards show it under the effect (EmotionPassiveCardUI, UIEmotionPassiveCardInven).
                { "flavor", text != null ? Clean(text.flavorText) : "" },
                { "type", card.State == MentalState.Positive ? "positive" : "negative" },
                { "applies_to", card.TargetType.ToString() },
                { "emotion_level", card.EmotionLevel },
            };
        }

        /// <summary>
        /// The page the game's page preview shows for an enemy's die (BattleUnitInformationUI.ShowPreviewCard). Two
        /// enemy passives show a fake page there instead of the real one, which is the point of them; reporting the
        /// real page would give it away. Once the clash starts the game shows the real page's name, as the combat
        /// log does.
        /// For key page 9100301 (PassiveAbility_1003012) the game makes the fake page the first time the player
        /// previews one of that unit's pages while it is lying, and the passive's effect then depends on which page
        /// that was. Reading the state counts as that first look, so this makes it the same way (same randomness).
        /// </summary>
        private static BattleDiceCardModel PreviewedCard(BattleDiceCardModel card)
        {
            BattleUnitModel owner = card?.owner;
            if (owner == null)
            {
                return card;
            }
            LorId bookId = owner.Book != null ? owner.Book.GetBookClassInfoId() : null;
            if (bookId == 9100301
                && owner.passiveDetail.PassiveList.Find(x => x.GetType() == typeof(PassiveAbility_1003012)) is PassiveAbility_1003012 lying
                && lying.isLying)
            {
                if (lying.lieCard == null && lying.originalCard == null)
                {
                    List<BattleDiceCardModel> hand = owner.allyCardDetail.GetHand();
                    if (hand.Count > 0)
                    {
                        lying.originalCard = card;
                        BattleDiceCardModel source = hand[UnityEngine.Random.Range(0, hand.Count)];
                        lying.lieCard = BattleDiceCardModel.CreatePlayingCard(source.XmlData);
                        var dice = new List<DiceBehaviour>();
                        foreach (DiceBehaviour d in lying.lieCard.GetBehaviourList())
                        {
                            DiceBehaviour copy = d.Copy();
                            if (d.Type == BehaviourType.Atk)
                            {
                                copy.Type = BehaviourType.Def;
                                copy.Detail = RandomUtil.SelectOne(new List<BehaviourDetail> { BehaviourDetail.Guard, BehaviourDetail.Evasion });
                            }
                            else if (d.Type == BehaviourType.Def)
                            {
                                copy.Type = BehaviourType.Atk;
                                copy.Detail = RandomUtil.SelectOne(new List<BehaviourDetail> { BehaviourDetail.Slash, BehaviourDetail.Penetrate, BehaviourDetail.Hit });
                            }
                            else if (d.Type == BehaviourType.Standby)
                            {
                                copy.Detail = RandomUtil.SelectOne(new List<BehaviourDetail>
                                {
                                    BehaviourDetail.Slash, BehaviourDetail.Penetrate, BehaviourDetail.Hit, BehaviourDetail.Guard, BehaviourDetail.Evasion,
                                });
                            }
                            dice.Add(copy);
                        }
                        lying.lieCard.XmlData.DiceBehaviourList = dice;
                        return lying.lieCard;
                    }
                }
                else if (lying.originalCard == card)
                {
                    return lying.lieCard;
                }
            }
            LorId enemyId = owner.UnitData?.unitData?.EnemyUnitId;
            if (enemyId == 9100531
                && owner.passiveDetail.PassiveList.Find(x => x is PassiveAbility_1005312) is PassiveAbility_1005312 liar)
            {
                PassiveAbility_1005312.LieCardInfo info = liar.lieCardInfoList.Find(x => x.equippedCard == card);
                if (info != null && info.lieCard != null)
                {
                    return info.lieCard;
                }
            }
            return card;
        }

        /// <summary>A page as the view wants it: without page_text, its dice and effect text are left out.</summary>
        private static JsonObject ForView(JsonObject page, StateView view)
        {
            if (view.PageText)
            {
                return page;
            }
            var slim = new JsonObject();
            foreach (KeyValuePair<string, object> kv in page)
            {
                if (kv.Key != "dice" && kv.Key != "effect")
                {
                    slim[kv.Key] = kv.Value;
                }
            }
            return slim;
        }

        /// <summary>
        /// Every speed die's attackers, by DieKey: the dice whose pages aim at it, as the arrows on screen show. Area
        /// pages' other targets count too, marked "area". Enemies' aims are left out where the reception hides them.
        /// </summary>
        private static Dictionary<string, List<object>> AimedAt()
        {
            var aims = new Dictionary<string, List<object>>();
            void Add(BattleUnitModel target, int targetDie, BattleUnitModel from, int fromDie, bool area)
            {
                if (target == null)
                {
                    return;
                }
                string key = DieKey(target, targetDie);
                if (!aims.TryGetValue(key, out List<object> list))
                {
                    aims[key] = list = new List<object>();
                }
                var aim = new JsonObject { { "unit_id", from.id }, { "unit_die", fromDie } };
                if (area)
                {
                    aim["area"] = true;
                }
                list.Add(aim);
            }

            bool enemyTargetsShown = GameAccess.Stage.IsVisibleEnemyTarget();
            foreach (BattleUnitModel u in BattleObjectManager.instance.GetAliveList(false))
            {
                List<BattlePlayingCardDataInUnitModel> slots = u.cardSlotDetail.cardAry;
                if (slots == null || (u.faction != Faction.Player && !enemyTargetsShown))
                {
                    continue;
                }
                for (int i = 0; i < slots.Count; i++)
                {
                    BattlePlayingCardDataInUnitModel playing = slots[i];
                    if (playing == null || playing.card == null)
                    {
                        continue;
                    }
                    Add(playing.target, playing.targetSlotOrder, u, i, false);
                    if (playing.subTargets != null)
                    {
                        foreach (BattlePlayingCardDataInUnitModel.SubTarget sub in playing.subTargets)
                        {
                            Add(sub.target, sub.targetSlotOrder, u, i, true);
                        }
                    }
                }
            }
            return aims;
        }

        private static string DieKey(BattleUnitModel unit, int die)
        {
            return unit.id + ":" + die;
        }

        private static JsonObject UnitJson(BattleUnitModel u, Awaiting awaiting, StateView view, Dictionary<string, List<object>> aims)
        {
            bool isLibrarian = u.faction == Faction.Player;
            var unit = new JsonObject
            {
                { "id", u.id },
                { "name", UnitName(u) },
                { "slot", u.index },
                { "dead", u.IsDead() },
            };
            if (u.IsDead())
            {
                return unit;
            }
            if (isLibrarian)
            {
                unit["controllable"] = u.IsControlable();
            }
            if (view.Has(StateSections.Units))
            {
                string form = UnitAppearance.FormName(u);
                if (form != null)
                {
                    unit["appearance"] = form;
                }
                unit["hp"] = (int)Math.Ceiling(u.hp);
                unit["max_hp"] = u.MaxHp;
                unit["stagger"] = u.breakDetail.breakGauge;
                unit["max_stagger"] = u.breakDetail.GetDefaultBreakGauge();
                unit["staggered"] = u.turnState == BattleUnitTurnState.BREAK || u.IsBreakLifeZero();
                unit["emotion_level"] = u.emotionDetail.EmotionLevel;
                unit["emotion_coins"] = u.emotionDetail.AllEmotionCoins.Count;
                unit["emotion_coins_needed"] = u.emotionDetail.MaximumCoinNumber;
            }
            // Light goes with the hand too: it decides which pages can be played.
            if (view.Has(StateSections.Units | StateSections.Hand))
            {
                if (isLibrarian)
                {
                    // The light pips: lit = available, dimmed = reserved by pages already on dice this scene (returned if
                    // those pages are removed), max = number of pips.
                    unit["light_available"] = u.cardSlotDetail.PlayPoint - u.cardSlotDetail.ReservedPlayPoint;
                    unit["light_reserved"] = u.cardSlotDetail.ReservedPlayPoint;
                    unit["light_max"] = u.cardSlotDetail.GetMaxPlayPoint();
                }
                else
                {
                    // The unit panel shows enemies' page count (their pages themselves stay hidden).
                    unit["hand_count"] = u.allyCardDetail.GetHand().Count;
                }
            }
            if (view.Has(StateSections.Units))
            {
                // As the unit panel shows them (BattleUnitInformationUI.SetOpenData).
                var resist = new JsonObject();
                foreach (BehaviourDetail d in new[] { BehaviourDetail.Slash, BehaviourDetail.Penetrate, BehaviourDetail.Hit })
                {
                    resist[d.ToString().ToLowerInvariant()] = new JsonObject
                    {
                        { "hp", Clean(u.GetResistHP_Text(d)) },
                        { "stagger", Clean(u.GetResistBP_Text(d)) },
                    };
                }
                unit["resistances"] = resist;
            }
            if (view.Has(StateSections.Dice))
            {
                unit["speed_dice"] = SpeedDiceJson(u, awaiting, view, aims);
            }
            if (view.Has(StateSections.Effects))
            {
                AddEffects(unit, u);
            }
            if (isLibrarian && view.Has(StateSections.Hand))
            {
                var hand = new List<object>();
                foreach (BattleDiceCardModel c in GameAccess.PlayableSources(u, out _))
                {
                    // With an owner, CardJson adds playable/target_ids, which only mean something while assigning.
                    hand.Add(ForView(CardJson(c, awaiting == Awaiting.AssignCards ? u : null, false), view));
                }
                unit["hand"] = hand;
            }
            return unit;
        }

        private static List<object> SpeedDiceJson(BattleUnitModel u, Awaiting awaiting, StateView view, Dictionary<string, List<object>> aims)
        {
            StageController stage = GameAccess.Stage;
            bool isLibrarian = u.faction == Faction.Player;
            bool hideDetails = !isLibrarian && stage.IsHideEnemyDiceAbilityInfo();
            bool enemyTargetsShown = stage.IsVisibleEnemyTarget();
            bool hideTargets = !isLibrarian && !enemyTargetsShown;
            var dice = new List<object>();
            bool diceRolled = awaiting == Awaiting.AssignCards || stage.Phase > StageController.StagePhase.ApplyLibrarianCardPhase;
            // speedDiceResult is null until the unit's first roll (scene start, units that join mid-battle).
            int diceCount = u.speedDiceResult != null ? u.speedDiceResult.Count : 0;
            for (int i = 0; i < diceCount; i++)
            {
                SpeedDice sd = u.speedDiceResult[i];
                var die = new JsonObject
                {
                    { "die", i },
                    { "speed", diceRolled ? (object)sd.value : null },
                    { "broken", sd.breaked },
                };
                if (isLibrarian)
                {
                    die["controllable"] = sd.isControlable;
                }
                List<BattlePlayingCardDataInUnitModel> slots = u.cardSlotDetail.cardAry;
                BattlePlayingCardDataInUnitModel playing = slots != null && i < slots.Count ? slots[i] : null;
                if (playing != null && playing.card != null)
                {
                    BattleDiceCardModel shown = isLibrarian ? playing.card : PreviewedCard(playing.card);
                    JsonObject page = hideDetails ? new JsonObject { { "name", shown.GetName() } } : ForView(CardJson(shown, null, false), view);
                    if (!hideTargets && playing.target != null)
                    {
                        page["target_id"] = playing.target.id;
                        page["target_die"] = playing.targetSlotOrder;
                        bool? clash = Clashes(playing, u, i);
                        if (clash.HasValue)
                        {
                            page["clash"] = clash.Value;
                        }
                        if (playing.subTargets != null && playing.subTargets.Count > 0)
                        {
                            var also = new List<object>();
                            foreach (BattlePlayingCardDataInUnitModel.SubTarget sub in playing.subTargets)
                            {
                                if (sub.target != null)
                                {
                                    also.Add(new JsonObject { { "target_id", sub.target.id }, { "target_die", sub.targetSlotOrder } });
                                }
                            }
                            page["also_targets"] = also;
                        }
                    }
                    die["page"] = page;
                }
                // On a librarian's die the attackers are enemies, so where their targets are hidden it says nothing.
                if (!isLibrarian || enemyTargetsShown)
                {
                    die["aimed_at_by"] = aims.TryGetValue(DieKey(u, i), out List<object> attackers) ? attackers : new List<object>();
                }
                if (!isLibrarian && enemyTargetsShown && awaiting == Awaiting.AssignCards)
                {
                    die["can_switch_clash"] = BattleActions.CanSwitchClash(u, i);
                }
                dice.Add(die);
            }
            return dice;
        }

        /// <summary>Status effects, abnormality pages, passives and Today's Shy Look's face.</summary>
        private static void AddEffects(JsonObject unit, BattleUnitModel u)
        {
            unit["status_effects"] = BufsJson(u.bufListDetail.GetActivatedBufList());
            List<object> ready = BufsJson(u.bufListDetail.GetReadyBufList());
            if (ready.Count > 0)
            {
                unit["status_effects_next_scene"] = ready;
            }

            var abnormality = new List<object>();
            foreach (BattleEmotionCardModel e in u.emotionDetail.GetSelectedCardList())
            {
                if (e?.XmlInfo != null)
                {
                    JsonObject pageJson = EmotionCardJson(e.XmlInfo);
                    int? pageFace = TimedMechanics.PageFaceOf(e);
                    if (pageFace.HasValue)
                    {
                        pageJson["face"] = pageFace.Value;
                    }
                    abnormality.Add(pageJson);
                }
            }
            unit["abnormality_pages"] = abnormality;

            // Only the passives the unit panel lists (activated ones).
            var passives = new List<object>();
            foreach (PassiveAbilityBase p in u.passiveDetail.PassiveList)
            {
                if (p != null && p.isActiavted && !p.destroyed && !string.IsNullOrEmpty(p.name))
                {
                    passives.Add(new JsonObject { { "name", Clean(p.name) }, { "desc", Clean(p.desc) } });
                }
            }
            unit["passives"] = passives;
            int? face = TimedMechanics.EnemyFace(u);
            if (face.HasValue)
            {
                unit["face"] = face.Value;
            }
        }

        /// <summary>
        /// Whether the page on a unit's die clashes, by the arrow UI's rule
        /// (BattleUnitTargetArrowManagerUI.UpdateTargetListData): the target die's page aims back at this die. Null
        /// where the reception hides the enemies' targets, since no clash arrow is drawn there.
        /// </summary>
        public static bool? Clashes(BattlePlayingCardDataInUnitModel playing, BattleUnitModel unit, int die)
        {
            if (playing.target.faction != Faction.Player && !GameAccess.Stage.IsVisibleEnemyTarget())
            {
                return null;
            }
            return AimsBack(playing.target, playing.targetSlotOrder, unit, die);
        }

        private static bool AimsBack(BattleUnitModel target, int targetDie, BattleUnitModel self, int selfDie)
        {
            List<BattlePlayingCardDataInUnitModel> slots = target.cardSlotDetail.cardAry;
            BattlePlayingCardDataInUnitModel back = slots != null && targetDie >= 0 && targetDie < slots.Count ? slots[targetDie] : null;
            return back != null && back.target == self && back.targetSlotOrder == selfDie;
        }

        private static List<object> BufsJson(List<BattleUnitBuf> bufs)
        {
            var list = new List<object>();
            foreach (BattleUnitBuf b in bufs)
            {
                if (b == null)
                {
                    continue;
                }
                string name = SafeText(() => b.bufActivatedName);
                if (string.IsNullOrEmpty(name))
                {
                    // Internal bookkeeping buffs with no keyword text: the player never sees these either.
                    continue;
                }
                list.Add(new JsonObject
                {
                    { "name", name },
                    { "stack", b.stack },
                    { "desc", SafeText(() => b.bufActivatedText) },
                });
            }
            return list;
        }

        /// <summary>A page. With an owner, also whether they can play it now and which unit ids it can target.</summary>
        private static JsonObject CardJson(BattleDiceCardModel c, BattleUnitModel owner, bool floorEgo)
        {
            JsonObject j = CardXmlJson(c.XmlData);
            var ordered = new JsonObject { { "handle", GameAccess.HandleOf(c) } };
            foreach (KeyValuePair<string, object> kv in j)
            {
                ordered[kv.Key] = kv.Value;
            }
            ordered["name"] = c.GetName();
            ordered["cost"] = c.GetCost();
            if (c.XmlData.IsPersonal())
            {
                ordered["kind"] = "personal_ego";
            }
            else if (floorEgo || c.XmlData.IsFloorEgo())
            {
                ordered["kind"] = "floor_ego";
            }
            List<object> markings = CardMarkings(c);
            if (markings.Count > 0)
            {
                ordered["markings"] = markings;
            }
            if (owner != null)
            {
                // Only whether it's greyed out: the game shows a player no reason.
                string why = GameAccess.WhyNotPlayable(owner, c, -1);
                ordered["playable"] = why == null;
                if (why == null)
                {
                    var targets = new List<object>();
                    foreach (BattleUnitModel t in GameAccess.TargetableUnits(c, owner))
                    {
                        targets.Add(t.id);
                    }
                    ordered["target_ids"] = targets;
                }
            }
            return ordered;
        }

        /// <summary>
        /// The icons a page shows on its face (BattleDiceCardUI.EnableAddedIcons): its card bufs that have an icon
        /// (Sprites/CardAddedIcon/&lt;keywordIconId&gt;), with the description the game shows on hover when they have one.
        /// Marks without text (Keter's Realization's unused E.G.O mark, Locked Potential's unused-page mark) are a bare
        /// icon for a player too, so only the icon id is reported.
        /// </summary>
        private static List<object> CardMarkings(BattleDiceCardModel c)
        {
            var list = new List<object>();
            List<BattleDiceCardBuf> bufs = SafeValue(() => c.GetBufList());
            if (bufs == null)
            {
                return list;
            }
            foreach (BattleDiceCardBuf b in bufs)
            {
                if (b == null || b.IsDestroyed() || SafeValue(() => b.GetBufIcon()) == null)
                {
                    continue;
                }
                var traverse = Traverse.Create(b);
                string icon = SafeValue(() => traverse.Property("keywordIconId").GetValue<string>());
                var m = new JsonObject { { "icon", icon } };
                // The hover tooltip shows only the description (BattleDiceCardBufUI.SetBufIcon), never a name.
                string desc = SafeText(() => b.bufActivatedText);
                if (!string.IsNullOrEmpty(desc))
                {
                    m["desc"] = desc;
                }
                if (b.Stack > 0)
                {
                    m["stack"] = b.Stack;
                }
                list.Add(m);
            }
            return list;
        }

        private static T SafeValue<T>(Func<T> read) where T : class
        {
            try
            {
                return read();
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static JsonObject CardXmlJson(DiceCardXmlInfo xml)
        {
            var dice = new List<object>();
            foreach (DiceBehaviour b in xml.DiceBehaviourList)
            {
                var die = new JsonObject
                {
                    { "type", DiceKind(b) },
                    { "min", b.Min },
                    { "max", b.Dice },
                };
                string desc = DescFor(b.Script);
                if (!string.IsNullOrEmpty(desc))
                {
                    die["effect"] = desc;
                }
                dice.Add(die);
            }
            var j = new JsonObject
            {
                { "id", GameAccess.IdText(xml.id) },
                { "name", xml.Name },
                { "cost", xml.Spec.Cost },
                { "range", xml.Spec.Ranged.ToString() },
                { "dice", dice },
            };
            string ability = Clean(Singleton<BattleCardAbilityDescXmlList>.Instance.GetAbilityDescString(xml));
            if (!string.IsNullOrEmpty(ability))
            {
                j["effect"] = ability;
            }
            if (xml.Spec.emotionLimit > 0)
            {
                j["emotion_level_required"] = xml.Spec.emotionLimit;
            }
            return j;
        }

        private static string DiceKind(DiceBehaviour b)
        {
            return DieTypeName(b.Type, b.Detail);
        }

        internal static string DieTypeName(BehaviourType type, BehaviourDetail detail)
        {
            string name = detail.ToString().ToLowerInvariant();
            return type == BehaviourType.Standby ? "counter_" + name : name;
        }

        private static string DescFor(string script)
        {
            if (string.IsNullOrEmpty(script))
            {
                return "";
            }
            return Clean(string.Join(" ", Singleton<BattleCardAbilityDescXmlList>.Instance.GetAbilityDesc(script)));
        }

        internal static string UnitName(BattleUnitModel u)
        {
            string name = u.UnitData?.unitData?.name;
            if (string.IsNullOrEmpty(name))
            {
                name = u.Book?.Name;
            }
            return name ?? "?";
        }

        private static string SafeText(Func<string> get)
        {
            try
            {
                return Clean(get());
            }
            catch (Exception)
            {
                // Some buffs build their text from state that isn't set up yet; skip the text, not the snapshot.
                return "";
            }
        }

        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "";
            }
            s = SpriteTag.Replace(s, m => m.Groups[1].Success ? "[" + m.Groups[1].Value + "]" : "");
            return RichText.Replace(s, "").Replace("\r\n", "\n").Trim();
        }
    }
}

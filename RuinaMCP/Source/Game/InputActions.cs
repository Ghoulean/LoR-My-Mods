using HarmonyLib;
using Opening;
using RuinaMCP.Mcp;
using StoryScene;
using UI;
using UnityEngine;
using UnityEngine.EventSystems;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The game inputs that aren't UI clicks: "click anywhere / Space to continue", right-click to go back, and
    /// Escape. The game reads these straight from UnityEngine.Input in Update(). Faking Input with Harmony isn't
    /// reliable: GetMouseButtonDown is a native call with no IL to patch, and the GetKey* wrappers are small
    /// enough for Mono to inline. So each tool calls the handler that the game's own Update would call, with the
    /// same guards. Main thread only.
    /// </summary>
    internal static class InputActions
    {
        private static readonly AccessTools.FieldRef<BattleFloorEndUI, bool> FloorEndAppear =
            AccessTools.FieldRefAccess<BattleFloorEndUI, bool>("_bAppear");

        private static readonly AccessTools.FieldRef<BattleFinalEndUI, bool> FinalEndAnimDone =
            AccessTools.FieldRefAccess<BattleFinalEndUI, bool>("_bAnimEnd");

        private static readonly AccessTools.FieldRef<StoryManager, bool> StoryOnlyAutoSkip =
            AccessTools.FieldRefAccess<StoryManager, bool>("OnlyAutoSkip");

        public static StoryManager ActiveStory()
        {
            foreach (StoryManager m in SceneObjects.All<StoryManager>())
            {
                if (m.isActiveAndEnabled)
                {
                    return m;
                }
            }
            return null;
        }

        public static BattleFloorEndUI ActiveFloorEnd()
        {
            foreach (BattleFloorEndUI f in SceneObjects.All<BattleFloorEndUI>())
            {
                if (f.isActiveAndEnabled && FloorEndAppear(f))
                {
                    return f;
                }
            }
            return null;
        }

        /// <summary>
        /// The reception's final Victory/Defeat banner, once its animation has finished and it waits for a click
        /// (BattleFinalEndUI.Update: _bAnimEnd and a mouse-up). While it animates this returns null.
        /// </summary>
        public static BattleFinalEndUI ClickableFinalEnd()
        {
            BattleManagerUI ui = SceneObjects.Singleton<BattleManagerUI>();
            BattleFinalEndUI final = ui != null && ui.ui_unitListInfoSummary != null ? ui.ui_unitListInfoSummary.battleFinalEndUI : null;
            return final != null && final.isActiveAndEnabled && FinalEndAnimDone(final) ? final : null;
        }

        private static readonly AccessTools.FieldRef<BattleFinalEndUI, bool> FinalEndVictory =
            AccessTools.FieldRefAccess<BattleFinalEndUI, bool>("_victory");

        private static readonly AccessTools.FieldRef<BattleFloorEndUI, bool> FloorEndVictory =
            AccessTools.FieldRefAccess<BattleFloorEndUI, bool>("_victory");

        /// <summary>
        /// What the waiting end banner says (BattleFinalEndUI.EndFinalBattle / BattleFloorEndUI.EndBattleInFloor keep
        /// it in _victory): the reception's final Victory/Defeat, or a wave or floor ending mid-reception. Null when
        /// none waits. Some battles have no banner after a win (an Abnormality rematch from the Credenza, Keter's
        /// Realization stages, which play their own win effect), so this is the only place a loss shows before the
        /// game leaves the battle.
        /// </summary>
        public static JsonObject EndBanner()
        {
            BattleFinalEndUI final = ClickableFinalEnd();
            if (final != null)
            {
                return new JsonObject { { "kind", "final" }, { "victory", FinalEndVictory(final) } };
            }
            BattleFloorEndUI floor = ActiveFloorEnd();
            if (floor != null)
            {
                return new JsonObject { { "kind", "floor" }, { "victory", FloorEndVictory(floor) } };
            }
            return null;
        }

        /// <summary>A Victory/Defeat or wave-end banner is waiting for a click.</summary>
        public static bool BattleEndBannerWaiting()
        {
            return ClickableFinalEnd() != null || ActiveFloorEnd() != null;
        }

        public static bool GachaPlaying()
        {
            return UIGachaEffect.instance != null && UIGachaEffect.instance.isActiveAndEnabled && UIGachaEffect.instance.IsAnimationPlaying();
        }

        /// <summary>"Click to continue" / Space: whichever of these is showing.</summary>
        // StoryManager ignores clicks on the dialogue while its conversation log or a popup covers it.
        public static void RequireStoryUncovered()
        {
            if (Flow.Overlay() == "conversation_log")
            {
                throw new ToolException("The conversation log covers the story; close_story_log closes it.");
            }
            if (Flow.PopupOpen())
            {
                throw new ToolException("A popup covers the story; answer_popup answers it.");
            }
        }

        public static string Advance()
        {
            StoryManager story = ActiveStory();
            if (story != null)
            {
                RequireStoryUncovered();
                if (GameWindows.StoryChoices(story) != null)
                {
                    // Clicks and skip stop at a branch: StoryManager.EndStory opens the choices instead of ending.
                    throw new ToolException("The story waits for a choice; see story.choices and choose_story_option.");
                }
                if (story.blockClick || StoryOnlyAutoSkip(story) || GameAccess.StoryEffectPlaying(story))
                {
                    return "The story is playing an effect that ignores clicks; call advance again shortly.";
                }
                // StoryManager.OnPointerClick is what clicking the dialogue box calls (Space calls ClickEvent too).
                story.OnPointerClick(new PointerEventData(EventSystem.current));
                return "story advanced";
            }
            BattleFinalEndUI finalEnd = ClickableFinalEnd();
            if (finalEnd != null)
            {
                finalEnd.OnSubmit();
                return "closed the end-of-reception banner";
            }
            BattleFloorEndUI floorEnd = ActiveFloorEnd();
            if (floorEnd != null)
            {
                floorEnd.OnSubmit();
                // OnSubmit only starts the fade-out; _bAppear stays true until it ends, so the banner would still
                // read as waiting (and a second submit would run the act-end callback again). BattleFinalEndUI
                // clears its own flag in OnSubmit; do the same here.
                FloorEndAppear(floorEnd) = false;
                return "closed the battle-end banner";
            }
            if (GachaPlaying())
            {
                UIGachaEffect.instance.OnCancel();
                return "skipped the book-burning animation";
            }
            // The controller lives for the whole session (DontDestroyOnLoad); IsEnabled is true only while the
            // opening movie plays.
            if (GameAccess.OpeningPlaying())
            {
                GameOpeningController.Instance.StopOpening();
                return "skipped the opening";
            }
            string announcement = Announcements.Advance();
            if (announcement != null)
            {
                return announcement;
            }
            throw new ToolException("Nothing on screen waits for a generic 'continue'. Use get_screen and click a button, or a battle tool.");
        }

        public static string SkipStory()
        {
            StoryManager story = ActiveStory();
            if (story != null)
            {
                RequireStoryUncovered();
                if (GameWindows.StoryChoices(story) != null)
                {
                    // Clicks and skip stop at a branch: StoryManager.EndStory opens the choices instead of ending.
                    throw new ToolException("The story waits for a choice; see story.choices and choose_story_option.");
                }
            }
            if (story == null)
            {
                if (GameAccess.OpeningPlaying())
                {
                    GameOpeningController.Instance.StopOpening();
                    return "skipped the opening";
                }
                throw new ToolException("No story scene is open.");
            }
            if (story.skipRoot != null && !story.skipRoot.activeInHierarchy)
            {
                throw new ToolException("This story can't be skipped (the game hides its skip button). Use advance.");
            }
            story.SkipAll();
            return "story skipped";
        }

        /// <summary>
        /// Right-click: the "back" of the library screens. Several of these handlers read what is hovered (for
        /// example, right-clicking a book slot on the invitation table removes that book), so right_click on an
        /// element hovers it first.
        /// </summary>
        public static string Back()
        {
            UI.UIController ui = UI.UIController.Instance;
            if (ui == null || !ui.gameObject.activeInHierarchy)
            {
                throw new ToolException("'back' only applies to library screens. Use get_screen to find a button instead.");
            }
            switch (ui.CurrentUIPhase)
            {
                case UIPhase.BattleSetting:
                    (ui.GetUIPanel(UIPanelType.BattleSetting) as UIBattleSettingPanel)?.OnCancel();
                    break;
                case UIPhase.FloorFeedingBookFixed:
                    if (GachaPlaying() || (UIGachaResultPopup.Instance != null && UIGachaResultPopup.Instance.gameObject.activeSelf))
                    {
                        throw new ToolException("Close the book-burning result first.");
                    }
                    (ui.GetUIPanel(UIPanelType.Book) as UIBookPanel)?.OnCancel();
                    break;
                case UIPhase.Invitation:
                    (ui.GetUIPanel(UIPanelType.Invitation) as UIInvitationPanel)?.OnCancel();
                    break;
                case UIPhase.Librarian:
                    (ui.GetUIPanel(UIPanelType.LibrarianInfo) as UILibrarianInfoPanel)?.OnCancel();
                    break;
                case UIPhase.Librarian_CardList:
                    (ui.GetUIPanel(UIPanelType.Page) as UICardPanel)?.OnCancel();
                    break;
                case UIPhase.Main_ItemList:
                    (ui.GetUIPanel(UIPanelType.ItemList) as UIEquipPageInventoryPanel)?.OnCancel();
                    break;
                case UIPhase.Story:
                    // The Credenza's panel object stays active on other screens, so go by the phase: only while the
                    // Credenza is the screen does its cancel do anything a right-click would.
                    foreach (UIStoryArchivesPanel archives in SceneObjects.All<UIStoryArchivesPanel>())
                    {
                        if (archives.isActiveAndEnabled)
                        {
                            archives.OnCancel();
                            return "closed the Credenza";
                        }
                    }
                    throw new ToolException("The Credenza's panel isn't open. Use get_screen to find a button.");
                default:
                    throw new ToolException("This screen (" + ui.CurrentUIPhase + ") has no right-click back. Use get_screen to find a button.");
            }
            return "back from " + ui.CurrentUIPhase;
        }

        public static string RightClick(int elementId)
        {
            UiDriver.Hover(elementId);
            return Back();
        }

        /// <summary>Escape: closes the top popup, or opens/closes the options menu.</summary>
        public static string Escape()
        {
            if (GachaPlaying())
            {
                UIGachaEffect.instance.OnCancel();
                return "skipped the book-burning animation";
            }
            UIPopupWindowManager popups = SceneObjects.Singleton<UIPopupWindowManager>();
            if (popups == null)
            {
                throw new ToolException("Escape does nothing here.");
            }
            popups.OnESC();
            return "escape";
        }
    }
}

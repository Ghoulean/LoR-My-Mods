using System;
using System.Collections.Generic;
using HarmonyLib;
using LOR_BattleUnit_UI;
using RuinaMCP.Mcp;
using UnityEngine;
using UnityEngine.UI;

namespace RuinaMCP.Game
{
    /// <summary>
    /// play_card shown as a player's clicks, so someone watching can follow what the agent does. Placing the page
    /// straight on the die only lit the die up. Each step calls the handler the mouse would, in the mouse's order:
    /// <list type="number">
    /// <item>Hover the librarian's speed die (SpeedDiceUI.OnPointerEnter: the arrows aimed at it), then click it
    /// (OnSubmit: the hand and key page panel open). Skipped while the librarian's hand is already open.</item>
    /// <item>Hover the page in the hand, then click it (BattleDiceCardUI.ShowDetail, OnPdSubmit): the page shows at
    /// the top of the screen, and the dotted preview arrow starts from the die.</item>
    /// <item>Move the pointer to the target die and hover it: the preview arrow follows, and the target's page, if
    /// any, shows at the top too.</item>
    /// <item>Double-click it. The first click places the page (BattleUnitCardsInHandUI.ApplySelectedCard); the
    /// second selects the die, which keeps its arrows, now including the new one, on screen.</item>
    /// </list>
    /// The preview arrow points at BattleUnitCardsInHandUI.mouseFollowingTransform, which FixedUpdate moves to the
    /// real cursor; while a play shows, a patch on FixedUpdate moves it to the animation's pointer instead. When a
    /// step can't be shown (the battle tutorial, which listens for the clicks itself; a page the hand doesn't
    /// draw; a click the game ignored), the page goes on directly, as before.
    /// <para>remove_card (RunRemove) and switch_clash_target (RunSwitch) are shown the same way: the librarian's
    /// die is hovered and clicked (the hand opens), then right-clicked (the page slides back into the hand); the
    /// enemy's die is hovered and clicked (the switch-target indicator lights up over it), then Tab is
    /// pressed.</para> Main thread only.
    /// </summary>
    internal static class BattleClicks
    {
        // ---- timings, in milliseconds of real time (see UiAnimation) ----

        // play_card:

        /// <summary>Hovering the librarian's die before clicking it, so the arrows aimed at it show.</summary>
        private const int DieHoverMs = 100;

        /// <summary>After switching the hand to E.G.O pages or back.</summary>
        private const int EgoSwitchMs = 100;

        /// <summary>Hovering a page in the hand (it grows) before clicking it.</summary>
        private const int CardHoverMs = 100;

        /// <summary>After the click on the page, with the preview arrow at the page, before the pointer moves.</summary>
        private const int CardSelectedMs = 50;

        /// <summary>The pointer's move from the page to the target die, drawing the preview arrow along.</summary>
        private const int PointerMoveMs = 100;

        /// <summary>Hovering the target die, with the clash preview at the top of the screen.</summary>
        private const int TargetHoverMs = 100;

        /// <summary>Between the two clicks of the double-click.</summary>
        private const int DoubleClickMs = 50;

        /// <summary>After the double-click, so the resulting arrows show before the tool returns.</summary>
        private const int ResultMs = 300;

        // remove_card:

        /// <summary>Hovering the librarian's die before clicking it (shorter than play_card's DieHoverMs).</summary>
        private const int RemoveHoverMs = 50;

        /// <summary>After the click on the librarian's die, so the hand shows with the page still on the die.</summary>
        private const int RemoveHandMs = 50;

        /// <summary>
        /// After the right-click, while the page slides back into the hand from the right: the hand's lerp
        /// (BattleUnitCardsInHandUI.ArrangeCardListInLerp, Lerptimer at 3 a second) settles in a third of a second.
        /// </summary>
        private const int ReturnMs = 350;

        // switch_clash_target (also DieHoverMs):

        /// <summary>After the click on the enemy's die, with the switch-target indicator lit, before Tab.</summary>
        private const int TabReadyMs = 150;

        /// <summary>Right after Tab, as the clash arrow moves from one librarian die to the next.</summary>
        private const int TabMs = 10;

        /// <summary>After Tab, so the new clash arrows show before the tool returns.</summary>
        private const int SwitchResultMs = 100;

        // ---- the pointer the preview arrow follows ----

        /// <summary>How long the pointer holds without a refresh: an animation cut short frees the arrow soon after.</summary>
        private const float PointerLeaseSeconds = 2f;

        private static Vector3 _pointerWorld;
        private static float _pointerUntil = -1f;

        public static void Install(Harmony harmony, Action<string> log)
        {
            try
            {
                harmony.Patch(AccessTools.Method(typeof(BattleUnitCardsInHandUI), "FixedUpdate"),
                    prefix: new HarmonyMethod(typeof(BattleClicks), nameof(FollowPointer)));
            }
            catch (Exception e)
            {
                log("play_card: could not hook BattleUnitCardsInHandUI.FixedUpdate; the preview arrow follows the real "
                    + "mouse instead of the shown pointer. " + e.Message);
            }
        }

        /// <summary>FixedUpdate prefix: while a play shows, the arrow's end follows its pointer, not the mouse.</summary>
        private static bool FollowPointer(BattleUnitCardsInHandUI __instance)
        {
            if (UiAnimation.Now >= _pointerUntil || __instance.mouseFollowingTransform == null)
            {
                return true;
            }
            __instance.mouseFollowingTransform.position = _pointerWorld;
            return false;
        }

        /// <summary>Puts the pointer at a screen point, as CursorManager.GetCursorWorldPosition turns the mouse's into world space.</summary>
        private static void PointAt(BattleUnitCardsInHandUI hand, Vector2 screen)
        {
            Camera cam = SceneObjects.Singleton<BattleCamManager>().mainCam;
            _pointerWorld = cam.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 0f));
            _pointerUntil = UiAnimation.Now + PointerLeaseSeconds;
            hand.mouseFollowingTransform.position = _pointerWorld;
        }

        private static void ReleasePointer()
        {
            _pointerUntil = -1f;
        }

        /// <summary>Where a UI element is drawn on screen, whichever canvas (and camera) draws it.</summary>
        private static Vector2 ScreenPoint(Transform t)
        {
            Camera cam = SceneObjects.Singleton<BattleCamManager>().mainCam;
            Canvas canvas = t.GetComponentInParent<Canvas>();
            if (canvas != null)
            {
                canvas = canvas.rootCanvas;
                if (canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                {
                    cam = null;
                }
                else if (canvas.worldCamera != null)
                {
                    cam = canvas.worldCamera;
                }
            }
            return RectTransformUtility.WorldToScreenPoint(cam, t.position);
        }

        /// <summary>The run behind play_card's steps: the clicks above, then the result through done.</summary>
        public static IEnumerator<int> Run(PlayRequest r, Action<JsonObject> done)
        {
            BattleManagerUI ui = SceneObjects.Singleton<BattleManagerUI>();
            BattleUnitCardsInHandUI hand = ui != null ? ui.ui_unitCardsInHand : null;
            SpeedDiceUI ownDie = DieUi(r.Unit, r.Die);
            SpeedDiceUI targetDie = DieUi(r.Target, r.TargetDie);
            if (!CanShow(ui, hand, ownDie, targetDie))
            {
                done(BattleActions.PlaceDirectly(r));
                yield return UiAnimation.PlayCardMs;
                yield break;
            }

            // A previous play leaves its target die selected so its arrows stay up between calls; let it go first,
            // and put down a page a player left picked up, or the click on the die below would place that page.
            ReleaseEnemyDie(ui);
            if (hand.IsCardSelected())
            {
                hand.SetToDefault();
            }

            // 1. The librarian's die: hover, then click. Skipped when that die is already selected with the
            // librarian's hand open; with the hand open on another of their dice, the die is clicked without the
            // hover, as the hand and panel are already up. (Placing a page closes the hand, as in vanilla
            // ApplySelectedCard, so a play after a play always shows this step.)
            bool librarianOpen = hand.SelectedModel == r.Unit && hand.IsActivated();
            if (ui.selectedAllyDice != ownDie || !librarianOpen)
            {
                if (ui.selectedAllyDice == ownDie)
                {
                    // Selected, but its hand isn't up: a click would only deselect it.
                    ui.selectedAllyDice = null;
                }
                PointAt(hand, ScreenPoint(ownDie.transform));
                ownDie.OnPointerEnter(null);
                if (!librarianOpen)
                {
                    yield return DieHoverMs;
                }
                if (!StillAssigning())
                {
                    done(Abandon(r, hand, ownDie));
                    yield break;
                }
                ownDie.OnSubmit(null);
                // The pointer heads for the hand; the selected die keeps its arrows (SpeedDiceUI.ClearTargetArrows).
                ownDie.OnPointerExit(null);
                if (ui.selectedAllyDice != ownDie || hand.SelectedModel != r.Unit)
                {
                    done(Abandon(r, hand, null));
                    yield break;
                }
                // No wait for the hand: the page is hovered while it slides in.
            }

            // 2. The page: switch the hand to E.G.O pages or back if needed, hover the page, click it.
            bool wasEgoHand = IsEgoHand(hand);
            if (!ShowHandFor(hand, r.Unit, r.Card))
            {
                done(Abandon(r, hand, null));
                yield break;
            }
            if (IsEgoHand(hand) != wasEgoHand)
            {
                yield return EgoSwitchMs;
            }
            BattleDiceCardUI cardUi = CardUi(hand, r.Card);
            if (cardUi == null || !StillAssigning())
            {
                done(Abandon(r, hand, null));
                yield break;
            }
            PointAt(hand, ScreenPoint(cardUi.transform));
            cardUi.ShowDetail();
            yield return CardHoverMs;
            if (!StillAssigning() || cardUi.GetClickableState() != BattleDiceCardUI.ClickableState.CanClick)
            {
                done(Abandon(r, hand, null));
                yield break;
            }
            // Where the page is now: with no wait after the hand opened, it slid in during the hover.
            Vector2 cardAt = ScreenPoint(cardUi.transform);
            PointAt(hand, cardAt);
            // OnClick draws the dotted arrow from the selected die to the pointer, and shows the page at the top.
            cardUi.OnPdSubmit(null);
            if (hand.GetSelectedCard() != cardUi)
            {
                done(Abandon(r, hand, null));
                yield break;
            }
            yield return CardSelectedMs;

            // 3. The pointer moves to the target die, the arrow along with it, and hovers it.
            float start = UiAnimation.Now;
            float t;
            do
            {
                if (!StillAssigning() || targetDie == null)
                {
                    done(Abandon(r, hand, null));
                    yield break;
                }
                t = (UiAnimation.Now - start) * 1000f / PointerMoveMs;
                PointAt(hand, Vector2.Lerp(cardAt, ScreenPoint(targetDie.transform), UiAnimation.Ease(t)));
                yield return 0;
            }
            while (t < 1f);
            targetDie.OnPointerEnter(null);
            yield return TargetHoverMs;
            if (!StillAssigning())
            {
                done(Abandon(r, hand, targetDie));
                yield break;
            }

            // 4. Double-click: the first places the page, the second brings up the arrows.
            targetDie.OnSubmit(null);
            if (hand.IsCardSelected())
            {
                // The game refused the click (it checks what CheckPlay did, so this shouldn't happen).
                done(Abandon(r, hand, targetDie));
                yield break;
            }
            yield return DoubleClickMs;
            if (r.Target.faction == Faction.Enemy && StillAssigning())
            {
                // Selects the enemy die, whose arrows then stay drawn (SpeedDiceUI.ClearTargetArrows).
                targetDie.OnSubmit(null);
            }
            targetDie.ClearTargetArrows();
            if (ui.selectedEnemyDice != targetDie)
            {
                // An ally's die: clicking it again would open that librarian's hand, so draw its arrows as a hover does.
                ui.ui_TargetArrow.ShowArrowsOf(r.Target, r.TargetDie, true);
            }
            done(BattleActions.PlayResult(r));
            yield return ResultMs;

            // The pointer moves off; the selected die keeps its arrows and its panel until the next play or combat.
            if (targetDie != null && StillAssigning())
            {
                targetDie.OnPointerExit(null);
            }
            ReleasePointer();
        }

        /// <summary>
        /// The run behind remove_card's steps, after BattleActions.CheckRemove: hover the librarian's die, click it
        /// unless that die is already selected with the hand open, right-click it, and let the page slide back.
        /// </summary>
        public static IEnumerator<int> RunRemove(BattleUnitModel unit, int die, Action<JsonObject> done)
        {
            BattleManagerUI ui = SceneObjects.Singleton<BattleManagerUI>();
            BattleUnitCardsInHandUI hand = ui != null ? ui.ui_unitCardsInHand : null;
            SpeedDiceUI ownDie = DieUi(unit, die);
            if (!CanShow(ui, hand, ownDie, ownDie) || EmptySlot == null)
            {
                done(BattleActions.RemoveDirectly(unit, die));
                yield return UiAnimation.PlayCardMs;
                yield break;
            }

            ReleaseEnemyDie(ui);
            if (hand.IsCardSelected())
            {
                hand.SetToDefault();
            }

            // 1. Hover the die, then click it so the librarian's hand is open when the page goes back to it.
            ownDie.OnPointerEnter(null);
            yield return RemoveHoverMs;
            if (!StillAssigning())
            {
                done(AbandonRemove(unit, die, ownDie));
                yield break;
            }
            if (ui.selectedAllyDice != ownDie || hand.SelectedModel != unit || !hand.IsActivated())
            {
                if (ui.selectedAllyDice == ownDie)
                {
                    // Selected, but its hand isn't up: a click would only deselect it.
                    ui.selectedAllyDice = null;
                }
                ownDie.OnSubmit(null);
                if (ui.selectedAllyDice != ownDie || hand.SelectedModel != unit)
                {
                    done(AbandonRemove(unit, die, ownDie));
                    yield break;
                }
                yield return RemoveHandMs;
                if (!StillAssigning())
                {
                    done(AbandonRemove(unit, die, ownDie));
                    yield break;
                }
            }

            // 2. Right-click (SpeedDiceUI.OnSubmit's right-click branch): DeselectCard returns the page to the hand
            // with the slide-in, redraws every target arrow (an enemy die this page had pulled into a clash goes
            // back to its own target), and keeps the arrows aimed at the selected die.
            EmptySlot.Invoke(ownDie, null);
            ui.ui_emotionInfoBar.UpdateCardsStateUI();
            BattlePlayingCardDataInUnitModel left = unit.cardSlotDetail.cardAry[die];
            if (left != null && left.target != null)
            {
                done(AbandonRemove(unit, die, ownDie));
                yield break;
            }
            done(BattleActions.RemoveResult(unit));

            // 3. The page slides back into the hand; the librarian stays selected, as after a player's right-click.
            yield return ReturnMs;
            if (StillAssigning())
            {
                ownDie.OnPointerExit(null);
            }
        }

        /// <summary>SpeedDiceUI's right-click handler; null if a game update renamed it (remove_card then goes on directly).</summary>
        private static readonly System.Reflection.MethodInfo EmptySlot = AccessTools.Method(typeof(SpeedDiceUI), "EmptySpeedDiceSlot");

        private static JsonObject AbandonRemove(BattleUnitModel unit, int die, SpeedDiceUI hovered)
        {
            Initializer.Log("remove_card: could not show the clicks; removing the page directly.");
            if (hovered != null)
            {
                hovered.OnPointerExit(null);
            }
            BattlePlayingCardDataInUnitModel left = unit.cardSlotDetail.cardAry[die];
            if (left == null || left.target == null)
            {
                return BattleActions.RemoveResult(unit);
            }
            return BattleActions.RemoveDirectly(unit, die);
        }

        /// <summary>
        /// The run behind switch_clash_target's steps, after BattleActions.CheckSwitch: hover the enemy's die and
        /// click it (skipped if it is already selected, as after a play_card aimed at it), which lights up the
        /// switch-target indicator over it, then press Tab (SpeedDiceSetter.OnClickSwitchTargetButton, as
        /// BattleUnitCardsInHandUI.Update does for the key).
        /// </summary>
        public static IEnumerator<int> RunSwitch(BattleUnitModel enemy, int die, Action<JsonObject> done)
        {
            BattleManagerUI ui = SceneObjects.Singleton<BattleManagerUI>();
            BattleUnitCardsInHandUI hand = ui != null ? ui.ui_unitCardsInHand : null;
            SpeedDiceUI enemyDie = DieUi(enemy, die);
            if (!CanShow(ui, hand, enemyDie, enemyDie))
            {
                done(BattleActions.SwitchDirectly(enemy, die, enemyDie));
                yield return UiAnimation.PlayCardMs;
                yield break;
            }

            if (hand.IsCardSelected())
            {
                hand.SetToDefault();
            }
            if (ui.selectedEnemyDice != enemyDie)
            {
                ReleaseEnemyDie(ui);
                enemyDie.OnPointerEnter(null);
                yield return DieHoverMs;
                if (!StillAssigning())
                {
                    enemyDie.OnPointerExit(null);
                    done(BattleActions.SwitchDirectly(enemy, die, enemyDie));
                    yield break;
                }
                // Selecting the die (BattleManagerUI.selectedEnemyDice's setter, SetClickedState) shows the indicator.
                enemyDie.OnSubmit(null);
                yield return TabReadyMs;
                if (!StillAssigning() || ui.selectedEnemyDice != enemyDie)
                {
                    enemyDie.OnPointerExit(null);
                    done(BattleActions.SwitchDirectly(enemy, die, enemyDie));
                    yield break;
                }
            }
            else
            {
                // Already selected: re-light the indicator for this die, which a hover on another of the unit's dice moves.
                enemyDie.SetEnableSwitchTargetObject(true);
                yield return TabReadyMs;
            }

            // Tab.
            string before = BattleActions.ClashPartner(enemy, die);
            enemy.view.speedDiceSetterUI.OnClickSwitchTargetButton(false);
            if (BattleActions.ClashPartner(enemy, die) == before)
            {
                // The indicator wasn't up (the key would have done nothing): switch through the die itself.
                Initializer.Log("switch_clash_target: the switch-target indicator wasn't up; switching directly.");
                done(BattleActions.SwitchDirectly(enemy, die, enemyDie));
            }
            else
            {
                done(BattleActions.SwitchResult(enemy, die));
            }
            yield return TabMs;
            yield return SwitchResultMs;
            if (StillAssigning())
            {
                enemyDie.OnPointerExit(null);
            }
        }

        private static SpeedDiceUI DieUi(BattleUnitModel unit, int die)
        {
            if (unit == null || unit.view == null || unit.view.speedDiceSetterUI == null)
            {
                return null;
            }
            return unit.view.speedDiceSetterUI.GetSpeedDiceByIndex(die);
        }

        /// <summary>Whether every step can be shown; otherwise the page goes on directly.</summary>
        private static bool CanShow(BattleManagerUI ui, BattleUnitCardsInHandUI hand, SpeedDiceUI ownDie, SpeedDiceUI targetDie)
        {
            if (ui == null || hand == null || hand.mouseFollowingTransform == null || ownDie == null || targetDie == null)
            {
                return false;
            }
            if (SceneObjects.Singleton<BattleCamManager>() == null)
            {
                return false;
            }
            // The battle tutorial listens for these clicks and moves on by itself; PlaceDirectly drives it instead.
            BattleTutorialManagerUI tutorial = SceneObjects.Singleton<BattleTutorialManagerUI>();
            if (tutorial != null && (tutorial.IsRunningTutorial || tutorial.IsRunningCreatureTutorial))
            {
                return false;
            }
            // SpeedDiceUI.OnSubmit ignores clicks while the act banner plays.
            return ui.ui_unitListInfoSummary == null || ui.ui_unitListInfoSummary.battleActUI == null
                || !ui.ui_unitListInfoSummary.battleActUI.isAnimPlaying;
        }

        private static bool StillAssigning()
        {
            return GameAccess.GetAwaiting() == Awaiting.AssignCards;
        }

        /// <summary>
        /// Shows the hand that holds the page: pages not in the librarian's hand (personal and floor E.G.O) sit
        /// behind the hand's E.G.O toggle. Decided by where the page is, not by card.XmlData.IsEgo(): personal pages
        /// a passive hands out, such as The Messenger's (PassiveAbility_250151, option Personal), are in the E.G.O
        /// hand (BattleUnitCardsInHandUI lists personalEgoDetail there) without being E.G.O pages.
        /// False when the toggle can't be switched.
        /// </summary>
        private static bool ShowHandFor(BattleUnitCardsInHandUI hand, BattleUnitModel unit, BattleDiceCardModel card)
        {
            bool wantEgo = !unit.allyCardDetail.GetHand().Contains(card);
            if (IsEgoHand(hand) == wantEgo)
            {
                return true;
            }
            Toggle toggle = Traverse.Create(hand).Field("toggle_ShowEgo").GetValue<Toggle>();
            if (toggle == null || !toggle.gameObject.activeInHierarchy || !toggle.interactable)
            {
                return false;
            }
            // A click on the toggle: it flips isOn, and its handler (OnClickEgoButton) switches the hand.
            toggle.isOn = wantEgo;
            if (IsEgoHand(hand) != wantEgo)
            {
                hand.OnClickEgoButton();
            }
            return IsEgoHand(hand) == wantEgo;
        }

        private static bool IsEgoHand(BattleUnitCardsInHandUI hand)
        {
            return hand.CurrentHandState == BattleUnitCardsInHandUI.HandState.EgoCard;
        }

        private static BattleDiceCardUI CardUi(BattleUnitCardsInHandUI hand, BattleDiceCardModel card)
        {
            foreach (BattleDiceCardUI c in hand.GetCardUIList())
            {
                if (c != null && c.gameObject.activeInHierarchy && c.CardModel == card)
                {
                    return c;
                }
            }
            return null;
        }

        /// <summary>
        /// Lets go of the enemy die a previous play selected, as clicking it again does, and closes its panel,
        /// which a click alone would leave up until the pointer next leaves a die.
        /// </summary>
        private static void ReleaseEnemyDie(BattleManagerUI ui)
        {
            SpeedDiceUI die = ui.selectedEnemyDice;
            if (die == null)
            {
                return;
            }
            ui.selectedEnemyDice = null;
            die.SetHighlight(false);
            BattleUnitInformationUI info = Traverse.Create(die).Field("enemyinfo").GetValue<BattleUnitInformationUI>();
            if (info != null)
            {
                info.CloseUnitInformation(true, -1);
            }
            die.ClearTargetArrows();
        }

        /// <summary>A step couldn't be shown: undo the half-done selection and place the page directly.</summary>
        private static JsonObject Abandon(PlayRequest r, BattleUnitCardsInHandUI hand, SpeedDiceUI hovered)
        {
            ReleasePointer();
            Initializer.Log("play_card: could not show the clicks; placing the page directly.");
            if (hovered != null)
            {
                hovered.OnPointerExit(null);
            }
            if (hand.IsCardSelected())
            {
                hand.SetToDefault();
            }
            return BattleActions.PlaceDirectly(r);
        }
    }
}

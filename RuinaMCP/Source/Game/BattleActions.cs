using System;
using System.Collections.Generic;
using LOR_DiceSystem;
using RuinaMCP.Mcp;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The player's battle inputs, each done the way the vanilla UI does it so the game's own bookkeeping (light,
    /// redirected clashes, card scripts' OnApplyCard/OnReleaseCard) runs unchanged. Main thread only.
    /// </summary>
    internal static class BattleActions
    {
        /// <summary>
        /// The battle's "Quick Mode" toggle (BattleEmotionInfo_AutoBtn). Pressed through the button's own submit
        /// handler, which flips RencounterManager.playAuto and shows the game's first-use tutorial if due.
        /// </summary>
        public static JsonObject SetQuickMode(bool on)
        {
            if (!GameAccess.InBattleScene())
            {
                throw new ToolException("Quick Mode is a battle setting; no battle is on screen.");
            }
            BattleEmotionInfo_AutoBtn button = SceneObjects.First<BattleEmotionInfo_AutoBtn>();
            RencounterManager rencounter = SceneObjects.Singleton<RencounterManager>();
            if (button == null || rencounter == null)
            {
                throw new ToolException("The Quick Mode toggle isn't on screen right now.");
            }
            if (rencounter.playAuto != on)
            {
                button.OnPdSubmit(null);
            }
            return new JsonObject { { "quick_mode", rencounter.playAuto } };
        }

        public static void Require(Awaiting expected)
        {
            Awaiting actual = GameAccess.GetAwaiting();
            if (actual != expected)
            {
                throw new ToolException("The game is not waiting for that: awaiting is '" + StateReader.AwaitingName(actual)
                    + "', not '" + StateReader.AwaitingName(expected) + "'. Call get_game_state or wait_for_input.");
            }
        }

        /// <summary>
        /// play_card as steps for MainThread.Poll: checked at once (a refused page fails the tool before anything
        /// moves), then placed the way a player's clicks place it, shown step by step (BattleClicks).
        /// </summary>
        public static Func<Step<JsonObject>> PlayCardSteps(int librarianId, int die, int handle, int targetId, int targetDie)
        {
            return UiAnimation.Steps(done => BattleClicks.Run(CheckPlay(librarianId, die, handle, targetId, targetDie), done));
        }

        /// <summary>
        /// Everything SpeedDiceUI.OnClickSpeedDice and BattleDiceCardUI.GetClickableState check before a page goes
        /// on a die, with an error that says which check failed.
        /// </summary>
        public static PlayRequest CheckPlay(int librarianId, int die, int handle, int targetId, int targetDie)
        {
            Require(Awaiting.AssignCards);
            BattleUnitModel unit = RequireControllableDie(librarianId, die);

            BattleDiceCardModel card = GameAccess.PlayableSources(unit, out List<BattleDiceCardModel> floorEgo)
                .Find(c => GameAccess.HandleOf(c) == handle);
            if (card == null)
            {
                card = floorEgo.Find(c => GameAccess.HandleOf(c) == handle);
            }
            if (card == null)
            {
                throw new ToolException("Page handle " + handle + " is not in librarian " + librarianId
                    + "'s hand, personal E.G.O or floor E.G.O pages. Handles come from get_game_state.");
            }
            string why = GameAccess.WhyNotPlayable(unit, card, die);
            if (why != null)
            {
                throw new ToolException("Cannot play '" + card.GetName() + "': " + why + ".");
            }

            BattleUnitModel target = GameAccess.FindUnit(targetId);
            if (target == null || target.IsDead())
            {
                throw new ToolException("No living unit with id " + targetId + ".");
            }
            if (!GameAccess.CanTarget(card, unit, target, targetDie))
            {
                throw new ToolException("'" + card.GetName() + "' cannot target die " + targetDie + " of unit " + targetId
                    + ". Valid target units for this page: [" + string.Join(", ", GameAccess.TargetableUnits(card, unit).ConvertAll(t => t.id.ToString()).ToArray())
                    + "]; die must be 0.." + (target.speedDiceResult.Count - 1) + " and not blocked.");
            }
            List<BattlePlayingCardDataInUnitModel> targetPages = target.cardSlotDetail.cardAry;
            BattlePlayingCardDataInUnitModel aiming = targetDie < targetPages.Count ? targetPages[targetDie] : null;
            return new PlayRequest
            {
                Unit = unit,
                Die = die,
                Card = card,
                Target = target,
                TargetDie = targetDie,
                Instant = card.GetSpec().Ranged == CardRange.Instance,
                AimedAt = aiming?.target,
                AimedAtDie = aiming != null ? aiming.targetSlotOrder : 0,
            };
        }

        /// <summary>
        /// Places a checked page at once, with no clicks shown: what clicking the hand card and then the target die
        /// does in the end (BattleUnitCardsInHandUI.ApplySelectedCard). For when the clicks can't be shown.
        /// </summary>
        public static JsonObject PlaceDirectly(PlayRequest r)
        {
            Require(Awaiting.AssignCards);
            SceneObjects.Singleton<BattleSoundManager>().PlaySound(EffectSoundType.CARD_APPLY, false);
            r.Unit.SetCurrentOrder(r.Die);
            r.Unit.cardSlotDetail.AddCard(r.Card, r.Target, r.TargetDie, false);
            GameAccess.RefreshCardUi();
            Tutorials.AfterPlayCard();
            return PlayResult(r);
        }

        /// <summary>play_card's result, read once the page is placed.</summary>
        public static JsonObject PlayResult(PlayRequest r)
        {
            var result = new JsonObject { { "ok", true } };
            if (r.Instant)
            {
                // AddCard's instant branch also clears the page on cardOrder's die (SpeedDiceUI.DeselectCard), as in vanilla.
                result["note"] = "Instant page: its effect resolved immediately. It does not occupy the die, and any page that was on the die went back to hand.";
            }
            else
            {
                BattlePlayingCardDataInUnitModel placed = r.Unit.cardSlotDetail.cardAry[r.Die];
                bool onDie = placed != null && placed.card == r.Card;
                result["placed"] = onDie;
                bool? clash = onDie && placed.target != null ? StateReader.Clashes(placed, r.Unit, r.Die) : null;
                if (clash.HasValue)
                {
                    result["clash"] = clash.Value;
                    // The target die aims here now but didn't before: AddCard redirected it. Left out with clash where
                    // the reception hides the enemies' targets.
                    if (clash.Value && r.AimedAt != null && (r.AimedAt != r.Unit || r.AimedAtDie != r.Die))
                    {
                        result["redirected_from"] = new JsonObject { { "unit_id", r.AimedAt.id }, { "unit_die", r.AimedAtDie } };
                    }
                }
                if (placed != null && placed.target != null && (placed.target != r.Target || placed.targetSlotOrder != r.TargetDie))
                {
                    result["note"] = "The game adjusted the target to unit " + placed.target.id + " die " + placed.targetSlotOrder + ".";
                }
            }
            result["light_available"] = r.Unit.cardSlotDetail.PlayPoint - r.Unit.cardSlotDetail.ReservedPlayPoint;
            return result;
        }

        /// <summary>
        /// remove_card as steps for MainThread.Poll: checked at once, then a right-click on the filled die
        /// (SpeedDiceUI.EmptySpeedDiceSlot / DeselectCard), shown step by step (BattleClicks.RunRemove).
        /// </summary>
        public static Func<Step<JsonObject>> RemoveCardSteps(int librarianId, int die)
        {
            return UiAnimation.Steps(done => BattleClicks.RunRemove(CheckRemove(librarianId, die), die, done));
        }

        public static BattleUnitModel CheckRemove(int librarianId, int die)
        {
            Require(Awaiting.AssignCards);
            BattleUnitModel unit = RequireControllableDie(librarianId, die);
            BattlePlayingCardDataInUnitModel playing = unit.cardSlotDetail.cardAry[die];
            if (playing == null || playing.target == null)
            {
                throw new ToolException("Die " + die + " of librarian " + librarianId + " has no page on it.");
            }
            return unit;
        }

        /// <summary>What the right-click does in the end, with no clicks shown. For when the clicks can't be shown.</summary>
        public static JsonObject RemoveDirectly(BattleUnitModel unit, int die)
        {
            Require(Awaiting.AssignCards);
            unit.SetCurrentOrder(die);
            unit.cardSlotDetail.AddCard(null, null, 0, false);
            SceneObjects.Singleton<BattleManagerUI>().ui_unitCardsInHand.UpdateListWithReturnAnim();
            GameAccess.RefreshCardUi();
            return RemoveResult(unit);
        }

        public static JsonObject RemoveResult(BattleUnitModel unit)
        {
            return new JsonObject { { "ok", true }, { "light_available", unit.cardSlotDetail.PlayPoint - unit.cardSlotDetail.ReservedPlayPoint } };
        }

        /// <summary>
        /// switch_clash_target as steps for MainThread.Poll: checked at once, then the enemy's die is selected and
        /// Tab pressed, shown step by step (BattleClicks.RunSwitch).
        /// </summary>
        public static Func<Step<JsonObject>> SwitchClashSteps(int enemyId, int die)
        {
            return UiAnimation.Steps(done => BattleClicks.RunSwitch(CheckSwitch(enemyId, die), die, done));
        }

        /// <summary>
        /// What lights up the switch-target indicator over an enemy's die (SpeedDiceUI.ShowSwitchableTarget): the
        /// die has a page, the reception shows enemy targets, and at least two librarian dice aimed at it could take
        /// its clash (BattleUnitModel.CanChangeAttackTarget: faster than it, unless an effect says otherwise).
        /// </summary>
        public static BattleUnitModel CheckSwitch(int enemyId, int die)
        {
            Require(Awaiting.AssignCards);
            BattleUnitModel enemy = GameAccess.FindUnit(enemyId);
            if (enemy == null || enemy.IsDead() || enemy.faction != Faction.Enemy)
            {
                throw new ToolException("No living enemy with id " + enemyId + ".");
            }
            if (die < 0 || die >= enemy.speedDiceResult.Count || die >= enemy.cardSlotDetail.cardAry.Count)
            {
                throw new ToolException("die must be 0.." + (Math.Min(enemy.speedDiceResult.Count, enemy.cardSlotDetail.cardAry.Count) - 1) + ".");
            }
            if (!GameAccess.Stage.IsVisibleEnemyTarget())
            {
                throw new ToolException("This reception hides the enemies' targets, so their clashes can't be switched.");
            }
            BattlePlayingCardDataInUnitModel page = enemy.cardSlotDetail.cardAry[die];
            if (page == null || page.card == null)
            {
                throw new ToolException("Die " + die + " of enemy " + enemyId + " has no page on it.");
            }
            int options = Switchable(enemy, die).Count;
            if (options < 2)
            {
                throw new ToolException("No clash to switch: " + options + " librarian " + (options == 1 ? "die" : "dice")
                    + " aimed at this die could take its clash; it takes at least 2. A librarian die can take it when its"
                    + " page targets this die and it is faster than this die (unless an effect forbids or forces the switch).");
            }
            return enemy;
        }

        /// <summary>Whether switch_clash_target would work on the enemy's die: CheckSwitch without the reasons.</summary>
        public static bool CanSwitchClash(BattleUnitModel enemy, int die)
        {
            List<BattlePlayingCardDataInUnitModel> pages = enemy.cardSlotDetail.cardAry;
            return GameAccess.Stage.IsVisibleEnemyTarget() && die < pages.Count && pages[die] != null
                && pages[die].card != null && Switchable(enemy, die).Count >= 2;
        }

        /// <summary>The librarian dice the enemy's die can switch its clash to, in the order Tab cycles them (SpeedDiceUI.ShowSwitchableTarget).</summary>
        private static List<KeyValuePair<BattleUnitModel, int>> Switchable(BattleUnitModel enemy, int die)
        {
            var list = new List<KeyValuePair<BattleUnitModel, int>>();
            foreach (BattleUnitModel unit in BattleObjectManager.instance.GetAliveList(Faction.Player))
            {
                List<BattlePlayingCardDataInUnitModel> cards = unit.cardSlotDetail.cardAry;
                if (cards == null || !unit.IsControlable())
                {
                    continue;
                }
                for (int i = 0; i < cards.Count; i++)
                {
                    if (cards[i] != null && cards[i].target == enemy && cards[i].targetSlotOrder == die
                        && unit.CanChangeAttackTarget(enemy, i, die))
                    {
                        list.Add(new KeyValuePair<BattleUnitModel, int>(unit, i));
                    }
                }
            }
            return list;
        }

        /// <summary>Who the enemy's die aims at, as "unit:die" (for telling whether Tab did anything).</summary>
        public static string ClashPartner(BattleUnitModel enemy, int die)
        {
            BattlePlayingCardDataInUnitModel page = enemy.cardSlotDetail.cardAry[die];
            return page == null || page.target == null ? "" : page.target.id + ":" + page.targetSlotOrder;
        }

        /// <summary>What Tab does in the end (SpeedDiceUI.OnClickSwitchTarget), with no clicks shown.</summary>
        public static JsonObject SwitchDirectly(BattleUnitModel enemy, int die, LOR_BattleUnit_UI.SpeedDiceUI enemyDie)
        {
            Require(Awaiting.AssignCards);
            if (enemyDie == null)
            {
                throw new ToolException("Enemy " + enemy.id + "'s die " + die + " isn't on screen.");
            }
            if (enemyDie.ShowSwitchableTarget(true))
            {
                enemyDie.OnClickSwitchTarget(false);
            }
            GameAccess.RefreshCardUi();
            return SwitchResult(enemy, die);
        }

        /// <summary>switch_clash_target's result: whom the die clashes with now, and the dice Tab cycles through.</summary>
        public static JsonObject SwitchResult(BattleUnitModel enemy, int die)
        {
            BattlePlayingCardDataInUnitModel page = enemy.cardSlotDetail.cardAry[die];
            var cycle = new List<object>();
            foreach (KeyValuePair<BattleUnitModel, int> d in Switchable(enemy, die))
            {
                cycle.Add(new JsonObject { { "librarian_id", d.Key.id }, { "die", d.Value } });
            }
            var result = new JsonObject { { "ok", true } };
            if (page != null && page.target != null)
            {
                result["target_id"] = page.target.id;
                result["target_die"] = page.targetSlotOrder;
            }
            result["cycle"] = cycle;
            return result;
        }

        public static JsonObject AutoAssign()
        {
            Require(Awaiting.AssignCards);
            // Vanilla's P key.
            GameAccess.Stage.SetAutoCardForPlayer();
            return new JsonObject { { "ok", true } };
        }

        public static JsonObject ClearAll()
        {
            Require(Awaiting.AssignCards);
            try
            {
                // Vanilla's Backspace key.
                GameAccess.Stage.SetUnequipCardAll();
            }
            catch (ArgumentOutOfRangeException)
            {
                // SpeedDiceSetter.DeselectAll walks every speed die UI, and SpeedDiceUI.DeselectCard indexes the unit's
                // dice with it, so it throws once a unit has fewer dice than UIs (seen in Hod's Realization). The key
                // press throws too, but Unity swallows that; here it would leave the rest of the pages on their dice.
                // Finish the job die by die, as remove_card does, then redraw what SetUnequipCardAll would have.
                Initializer.Log("clear_all_cards: the game's clear-all threw (a unit has fewer dice than dice UIs); removing the pages die by die.");
                foreach (BattleUnitModel unit in BattleObjectManager.instance.GetAliveList(Faction.Player))
                {
                    if (!unit.passiveDetail.IsActionable() || !unit.bufListDetail.IsActionable() || !unit.bufListDetail.IsControlable())
                    {
                        continue;
                    }
                    int dice = Math.Min(unit.speedDiceResult.Count, unit.cardSlotDetail.cardAry.Count);
                    for (int i = 0; i < dice; i++)
                    {
                        BattlePlayingCardDataInUnitModel playing = unit.cardSlotDetail.cardAry[i];
                        if (unit.speedDiceResult[i].isControlable && playing != null && playing.target != null)
                        {
                            unit.SetCurrentOrder(i);
                            unit.cardSlotDetail.AddCard(null, null, 0, false);
                        }
                    }
                }
                BattleManagerUI ui = SceneObjects.Singleton<BattleManagerUI>();
                ui.ui_TargetArrow.UpdateTargetList();
                ui.ui_unitInformationPlayer.ReleaseSelectedCard();
                ui.ui_unitInformationPlayer.CloseUnitInformation(true, -1);
                ui.ui_unitCardsInHand.OnPointerOverInSpeedDice = null;
                ui.ui_unitCardsInHand.SetToDefault();
                ui.ui_emotionInfoBar.UpdateCardsStateUI();
                GameAccess.RefreshCardUi();
            }
            return new JsonObject { { "ok", true } };
        }

        /// <summary>
        /// One frame of "press Space": StageController.CheckInput(true) does what the key would in the current phase
        /// (skip the scene banner, stop the dice, or start combat), with the game's own guards.
        /// </summary>
        public static void PressConfirm()
        {
            GameAccess.Stage.CheckInput(true);
        }

        public static bool CanStartCombatThisFrame()
        {
            return !GameAccess.IsInputDelayActive() && !SceneObjects.Singleton<BattleCamManager>().IsCamIsReturning;
        }

        /// <summary>When the last abnormality page was picked, on UiAnimation's clock.</summary>
        private static float _emotionPickedAt = float.NegativeInfinity;

        /// <summary>
        /// choose_emotion_card as steps for MainThread.Poll: lets the panel show, picks the page and, for a page that
        /// goes to one librarian, picks that librarian too when targetId is given.
        /// </summary>
        public static Func<Step<JsonObject>> ChooseEmotionCardSteps(int index, int? targetId)
        {
            return UiAnimation.Steps(done => RunChooseEmotionCard(index, targetId, done));
        }

        /// <summary>choose_emotion_target as steps for MainThread.Poll, for a page picked by an earlier call.</summary>
        public static Func<Step<JsonObject>> ChooseEmotionTargetSteps(int librarianId)
        {
            return UiAnimation.Steps(done => RunChooseEmotionTarget(librarianId, done));
        }

        /// <summary>choose_floor_ego as steps for MainThread.Poll: lets the panel show, then picks the page.</summary>
        public static Func<Step<JsonObject>> ChooseFloorEgoSteps(int index)
        {
            return UiAnimation.Steps(done => RunChooseFloorEgo(index, done));
        }

        private static IEnumerator<int> RunChooseEmotionCard(int index, int? targetId, Action<JsonObject> done)
        {
            // Checked before the wait, so a refused call fails at once, and again after it, as a person at the game
            // can pick a page meanwhile.
            RequireEmotionCandidate(index);
            if (targetId.HasValue)
            {
                RequireLivingLibrarian(targetId.Value);
            }
            yield return UiAnimation.ChoiceShowMs;

            EmotionCardXmlInfo card = ChooseEmotionCard(index);
            var result = new JsonObject { { "ok", true }, { "picked", StateReader.EmotionCardJson(card)["name"] } };
            if (card.TargetType != EmotionTargetType.SelectOne)
            {
                result["next"] = "call wait_for_input";
            }
            else if (!targetId.HasValue)
            {
                result["next"] = "this page applies to one librarian: call wait_for_input, then choose_emotion_target";
            }
            else
            {
                yield return UiAnimation.EmotionTargetMs;
                // The librarian selectors open 0.1s after the pick (LevelUpUI.OnSelectRoutine), in game time.
                while (GameAccess.GetAwaiting() != Awaiting.EmotionTarget)
                {
                    yield return 0;
                }
                ChooseEmotionTarget(targetId.Value);
                result["target_id"] = targetId.Value;
                result["next"] = "call wait_for_input";
            }
            done(result);
        }

        private static IEnumerator<int> RunChooseEmotionTarget(int librarianId, Action<JsonObject> done)
        {
            Require(Awaiting.EmotionTarget);
            RequireLivingLibrarian(librarianId);
            float remainingMs = UiAnimation.EmotionTargetMs - (UiAnimation.Now - _emotionPickedAt) * 1000f;
            if (remainingMs > 0f)
            {
                yield return (int)Math.Ceiling(remainingMs);
            }
            ChooseEmotionTarget(librarianId);
            done(new JsonObject { { "ok", true }, { "next", "call wait_for_input" } });
        }

        private static IEnumerator<int> RunChooseFloorEgo(int index, Action<JsonObject> done)
        {
            RequireEgoCandidate(index);
            yield return UiAnimation.ChoiceShowMs;
            ChooseFloorEgo(index);
            done(new JsonObject { { "ok", true }, { "next", "call wait_for_input" } });
        }

        private static EmotionPassiveCardUI RequireEmotionCandidate(int index)
        {
            Require(Awaiting.EmotionCard);
            List<EmotionPassiveCardUI> candidates = GameAccess.GetEmotionCandidates();
            if (index < 0 || index >= candidates.Count)
            {
                throw new ToolException("index must be 0.." + (candidates.Count - 1) + ".");
            }
            return candidates[index];
        }

        private static BattleDiceCardUI RequireEgoCandidate(int index)
        {
            Require(Awaiting.FloorEgo);
            List<BattleDiceCardUI> candidates = GameAccess.GetEgoCandidates();
            if (index < 0 || index >= candidates.Count)
            {
                throw new ToolException("index must be 0.." + (candidates.Count - 1) + ".");
            }
            return candidates[index];
        }

        private static BattleUnitModel RequireLivingLibrarian(int librarianId)
        {
            BattleUnitModel unit = GameAccess.FindUnit(librarianId);
            if (unit == null || unit.faction != Faction.Player || unit.IsDead() || unit.IsExtinction())
            {
                throw new ToolException("No living librarian with id " + librarianId + ".");
            }
            return unit;
        }

        /// <summary>Same as clicking an abnormality page (EmotionPassiveCardUI.OnSubmit).</summary>
        private static EmotionCardXmlInfo ChooseEmotionCard(int index)
        {
            EmotionPassiveCardUI picked = RequireEmotionCandidate(index);
            SceneObjects.Singleton<BattleSoundManager>().PlaySound(EffectSoundType.ABNORMALITY_CARD_SELECT, false);
            EmotionCardXmlInfo card = picked.Card;
            // OnSelectPassive also marks every candidate done (DoneSelection), which blocks a second pick.
            SceneObjects.Singleton<BattleManagerUI>().ui_levelup.OnSelectPassive(picked);
            _emotionPickedAt = UiAnimation.Now;
            return card;
        }

        /// <summary>Same as clicking the "select" button over a librarian (AbCardSelector.OnClickSelectButton).</summary>
        private static void ChooseEmotionTarget(int librarianId)
        {
            Require(Awaiting.EmotionTarget);
            BattleUnitModel unit = RequireLivingLibrarian(librarianId);
            SceneObjects.Singleton<BattleManagerUI>().ui_levelup.OnClickTargetUnit(unit);
            SceneObjects.Singleton<BattleManagerUI>().ui_unitCardsInHand.SetToDefault();
        }

        /// <summary>Same as clicking a floor E.G.O page in the level-up panel (BattleDiceCardUI.OnPdSubmit).</summary>
        private static void ChooseFloorEgo(int index)
        {
            SceneObjects.Singleton<BattleManagerUI>().ui_levelup.OnSelectEgoCard(RequireEgoCandidate(index));
        }

        private static BattleUnitModel RequireControllableDie(int librarianId, int die)
        {
            BattleUnitModel unit = GameAccess.FindUnit(librarianId);
            if (unit == null || unit.faction != Faction.Player || unit.IsDead())
            {
                throw new ToolException("No living librarian with id " + librarianId + ".");
            }
            if (!unit.IsControlable())
            {
                throw new ToolException("Librarian " + librarianId + " cannot be controlled this scene.");
            }
            if (unit.turnState == BattleUnitTurnState.BREAK)
            {
                throw new ToolException("Librarian " + librarianId + " is staggered.");
            }
            if (die < 0 || die >= unit.speedDiceResult.Count)
            {
                throw new ToolException("Librarian " + librarianId + " has dice 0.." + (unit.speedDiceResult.Count - 1) + ".");
            }
            SpeedDice sd = unit.speedDiceResult[die];
            if (sd.breaked)
            {
                throw new ToolException("Die " + die + " is broken (staggered) this scene.");
            }
            if (!sd.isControlable)
            {
                throw new ToolException("Die " + die + " is not controllable this scene.");
            }
            return unit;
        }
    }

    /// <summary>A play_card request that passed BattleActions.CheckPlay.</summary>
    internal sealed class PlayRequest
    {
        public BattleUnitModel Unit;
        public int Die;
        public BattleDiceCardModel Card;
        public BattleUnitModel Target;
        public int TargetDie;
        public bool Instant;

        /// <summary>Whom the target die aimed at before the play (null for no page), to report a redirect.</summary>
        public BattleUnitModel AimedAt;
        public int AimedAtDie;
    }
}

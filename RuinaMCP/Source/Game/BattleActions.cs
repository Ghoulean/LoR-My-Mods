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
        /// Frames the screen gets to draw after play_card places a page, before the tool returns: a stand-in for the
        /// time a player's two clicks take, so a page placed and combat started at once still shows on screen first.
        /// </summary>
        private const int PlayCardFrames = 5;

        /// <summary>play_card as steps for MainThread.Poll: place the page, then wait PlayCardFrames frames.</summary>
        public static Func<Step<JsonObject>> PlayCardSteps(int librarianId, int die, int handle, int targetId, int targetDie)
        {
            JsonObject result = null;
            int waitFrames = 0;
            return () =>
            {
                if (result == null)
                {
                    result = PlayCard(librarianId, die, handle, targetId, targetDie);
                    waitFrames = PlayCardFrames;
                }
                if (waitFrames > 0)
                {
                    waitFrames--;
                    return Step<JsonObject>.Wait;
                }
                return new Step<JsonObject>(result);
            };
        }

        /// <summary>Same path as clicking a hand card, then a target speed die (SpeedDiceUI.OnClickSpeedDice).</summary>
        public static JsonObject PlayCard(int librarianId, int die, int handle, int targetId, int targetDie)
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

            bool instant = card.GetSpec().Ranged == CardRange.Instance;
            SceneObjects.Singleton<BattleSoundManager>().PlaySound(EffectSoundType.CARD_APPLY, false);
            unit.SetCurrentOrder(die);
            unit.cardSlotDetail.AddCard(card, target, targetDie, false);
            GameAccess.RefreshCardUi();
            Tutorials.AfterPlayCard();

            var result = new JsonObject { { "ok", true } };
            if (instant)
            {
                // AddCard's instant branch also clears the page on cardOrder's die (SpeedDiceUI.DeselectCard), as in vanilla.
                result["note"] = "Instant page: its effect resolved immediately. It does not occupy the die, and any page that was on the die went back to hand.";
            }
            else
            {
                BattlePlayingCardDataInUnitModel placed = unit.cardSlotDetail.cardAry[die];
                result["placed"] = placed != null && placed.card == card;
                if (placed != null && placed.target != null && (placed.target.id != targetId || placed.targetSlotOrder != targetDie))
                {
                    result["note"] = "The game adjusted the target to unit " + placed.target.id + " die " + placed.targetSlotOrder + ".";
                }
            }
            result["light_available"] = unit.cardSlotDetail.PlayPoint - unit.cardSlotDetail.ReservedPlayPoint;
            return result;
        }

        /// <summary>Same as right-clicking a filled speed die (SpeedDiceUI.EmptySpeedDiceSlot / DeselectCard).</summary>
        public static JsonObject RemoveCard(int librarianId, int die)
        {
            Require(Awaiting.AssignCards);
            BattleUnitModel unit = RequireControllableDie(librarianId, die);
            BattlePlayingCardDataInUnitModel playing = unit.cardSlotDetail.cardAry[die];
            if (playing == null || playing.target == null)
            {
                throw new ToolException("Die " + die + " of librarian " + librarianId + " has no page on it.");
            }
            unit.SetCurrentOrder(die);
            unit.cardSlotDetail.AddCard(null, null, 0, false);
            SceneObjects.Singleton<BattleManagerUI>().ui_unitCardsInHand.UpdateListWithReturnAnim();
            GameAccess.RefreshCardUi();
            return new JsonObject { { "ok", true }, { "light_available", unit.cardSlotDetail.PlayPoint - unit.cardSlotDetail.ReservedPlayPoint } };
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

        /// <summary>Same as clicking an abnormality page (EmotionPassiveCardUI.OnSubmit).</summary>
        public static EmotionCardXmlInfo ChooseEmotionCard(int index)
        {
            Require(Awaiting.EmotionCard);
            List<EmotionPassiveCardUI> candidates = GameAccess.GetEmotionCandidates();
            if (index < 0 || index >= candidates.Count)
            {
                throw new ToolException("index must be 0.." + (candidates.Count - 1) + ".");
            }
            EmotionPassiveCardUI picked = candidates[index];
            SceneObjects.Singleton<BattleSoundManager>().PlaySound(EffectSoundType.ABNORMALITY_CARD_SELECT, false);
            EmotionCardXmlInfo card = picked.Card;
            // OnSelectPassive also marks every candidate done (DoneSelection), which blocks a second pick.
            SceneObjects.Singleton<BattleManagerUI>().ui_levelup.OnSelectPassive(picked);
            return card;
        }

        /// <summary>Same as clicking the "select" button over a librarian (AbCardSelector.OnClickSelectButton).</summary>
        public static void ChooseEmotionTarget(int librarianId)
        {
            Require(Awaiting.EmotionTarget);
            BattleUnitModel unit = GameAccess.FindUnit(librarianId);
            if (unit == null || unit.faction != Faction.Player || unit.IsDead() || unit.IsExtinction())
            {
                throw new ToolException("No living librarian with id " + librarianId + ".");
            }
            SceneObjects.Singleton<BattleManagerUI>().ui_levelup.OnClickTargetUnit(unit);
            SceneObjects.Singleton<BattleManagerUI>().ui_unitCardsInHand.SetToDefault();
        }

        /// <summary>Same as clicking a floor E.G.O page in the level-up panel (BattleDiceCardUI.OnPdSubmit).</summary>
        public static void ChooseFloorEgo(int index)
        {
            Require(Awaiting.FloorEgo);
            List<BattleDiceCardUI> candidates = GameAccess.GetEgoCandidates();
            if (index < 0 || index >= candidates.Count)
            {
                throw new ToolException("index must be 0.." + (candidates.Count - 1) + ".");
            }
            SceneObjects.Singleton<BattleManagerUI>().ui_levelup.OnSelectEgoCard(candidates[index]);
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
}

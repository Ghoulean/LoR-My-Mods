using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using LOR_DiceSystem;

namespace RuinaMCP.Game
{
    /// <summary>What the game is waiting for, as far as an agent is concerned.</summary>
    internal enum Awaiting
    {
        /// <summary>Not in a battle. Out-of-battle screens are read-only in this prototype.</summary>
        NotInBattle,
        /// <summary>Animations, combat or a transition are playing. Call wait_for_input.</summary>
        Busy,
        /// <summary>Speed dice are spinning; the player stops them (Space in vanilla).</summary>
        RollSpeedDice,
        /// <summary>Card assignment: play/remove pages, then start combat.</summary>
        AssignCards,
        /// <summary>Pick one of the offered abnormality (emotion) pages.</summary>
        EmotionCard,
        /// <summary>The picked abnormality page applies to one librarian: pick which.</summary>
        EmotionTarget,
        /// <summary>Pick one of the offered floor E.G.O pages.</summary>
        FloorEgo,
        /// <summary>A story/dialogue box is open mid-battle. Needs a human click in this prototype.</summary>
        StoryDialog,
        /// <summary>A popup (tutorial manual, alarm) is open. Needs a human click in this prototype.</summary>
        Popup,
        /// <summary>The reception is over (won or lost).</summary>
        BattleOver,
    }

    /// <summary>
    /// Access to game internals: private fields the UI reads (via Harmony's AccessTools, without patching anything),
    /// stable handles for card objects, and the "what is the game waiting for" check.
    /// </summary>
    internal static class GameAccess
    {
        private static readonly AccessTools.FieldRef<StageController, bool> FirstInputEntered =
            AccessTools.FieldRefAccess<StageController, bool>("_bFirstInputEntered");

        private static readonly AccessTools.FieldRef<StageController, bool> CalledRoundStartSystem =
            AccessTools.FieldRefAccess<StageController, bool>("_bCalledRoundStart_system");

        private static readonly AccessTools.FieldRef<LevelUpUI, bool> NeedUnitSelection =
            AccessTools.FieldRefAccess<LevelUpUI, bool>("_needUnitSelection");

        private static readonly AccessTools.FieldRef<LevelUpUI, EmotionCardXmlInfo> LevelUpSelectedCard =
            AccessTools.FieldRefAccess<LevelUpUI, EmotionCardXmlInfo>("_selectedCard");

        private static readonly AccessTools.FieldRef<EmotionPassiveCardUI, bool> PassiveDoneSelect =
            AccessTools.FieldRefAccess<EmotionPassiveCardUI, bool>("_bDoneSelect");

        private static readonly AccessTools.FieldRef<StoryScene.StoryManager, bool> StoryDisplaying =
            AccessTools.FieldRefAccess<StoryScene.StoryManager, bool>("_isDisplaying");

        // StoryManager plays two scripted effects that ignore clicks (ClickEvent returns early): Xiao's change as her
        // act 1 closing story ends (it ends the story when done) and Yan's yarn change in chapter 6.
        private static readonly AccessTools.FieldRef<StoryScene.StoryManager, bool> StoryXiaoEffect =
            AccessTools.FieldRefAccess<StoryScene.StoryManager, bool>("_bXiaoSpecialEffectPlaying");

        private static readonly AccessTools.FieldRef<StoryScene.StoryManager, bool> StoryYanEffect =
            AccessTools.FieldRefAccess<StoryScene.StoryManager, bool>("_bYanSpecialEffectPlaying");

        private static readonly AccessTools.FieldRef<UI.UIController, bool> UiTransition =
            AccessTools.FieldRefAccess<UI.UIController, bool>("_transition");

        // Card objects have no id that is unique per copy (two copies of a page share an id), so hand each object a
        // number the agent can send back. Weak keys: cards that leave the battle don't pin memory.
        private static readonly ConditionalWeakTable<object, HandleBox> Handles = new ConditionalWeakTable<object, HandleBox>();
        private static int _nextHandle = 1;

        /// <summary>Vanilla ids as plain numbers ("607001"); mod content as "packageId:id". ParseId reads both.</summary>
        public static string IdText(LorId id)
        {
            return string.IsNullOrEmpty(id.packageId) ? id.id.ToString(System.Globalization.CultureInfo.InvariantCulture) : id.packageId + ":" + id.id;
        }

        public static int HandleOf(object obj)
        {
            return Handles.GetValue(obj, _ => new HandleBox(_nextHandle++)).Value;
        }

        public static StageController Stage
        {
            get
            {
                return Singleton<StageController>.Instance;
            }
        }

        public static bool InBattleScene()
        {
            GameSceneManager scenes = GameSceneManager.Instance;
            return scenes != null && scenes.battleScene != null && scenes.battleScene.gameObject.activeSelf
                && SceneObjects.Singleton<BattleManagerUI>() != null && BattleObjectManager.instance != null
                && Stage.GetStageModel() != null;
        }

        public static string SceneName()
        {
            // The opening movie plays over everything (its controller is DontDestroyOnLoad) and takes any key or
            // click to skip, so it's a scene of its own rather than "busy".
            if (OpeningPlaying())
            {
                return "opening";
            }
            GameSceneManager scenes = GameSceneManager.Instance;
            if (scenes == null)
            {
                return "loading";
            }
            if (scenes.battleScene != null && scenes.battleScene.gameObject.activeSelf)
            {
                return "battle";
            }
            if (scenes.storyRoot != null && scenes.storyRoot.gameObject.activeSelf)
            {
                return "story";
            }
            if (scenes.video != null && scenes.video.gameObject.activeSelf)
            {
                return "video";
            }
            if (scenes.uIController != null && scenes.uIController.gameObject.activeSelf)
            {
                return "library";
            }
            if (scenes.titleScene != null && scenes.titleScene.gameObject.activeSelf)
            {
                return "title";
            }
            return "unknown";
        }

        public static bool OpeningPlaying()
        {
            Opening.GameOpeningController opening = Opening.GameOpeningController.Instance;
            return opening != null && opening.IsEnabled;
        }

        /// <summary>The dialogue line is still being typed out (a click would only finish the line).</summary>
        public static bool StoryTyping(StoryScene.StoryManager story)
        {
            return StoryDisplaying(story) || story.blockClick;
        }

        /// <summary>A scripted story effect is playing and the story ignores clicks until it ends.</summary>
        public static bool StoryEffectPlaying(StoryScene.StoryManager story)
        {
            return StoryXiaoEffect(story) || StoryYanEffect(story);
        }

        /// <summary>The library UI is between screens (UIController.CallUIPhase_FullTransitionAnim).</summary>
        // UIBattleSettingPanel.IsRunningLightSpread: Keter's Realization stages start with a bloom animation
        // (StartLightSpreadProcess) while the setup screen stays up, then load the battle.
        private static readonly AccessTools.FieldRef<UI.UIBattleSettingPanel, bool> LightSpreadRunning =
            AccessTools.FieldRefAccess<UI.UIBattleSettingPanel, bool>("IsRunningLightSpread");

        public static bool UiTransitioning()
        {
            UI.UIController ui = UI.UIController.Instance;
            if (ui == null || !ui.gameObject.activeInHierarchy)
            {
                return false;
            }
            if (ui.GetUIPanel(UI.UIPanelType.BattleSetting) is UI.UIBattleSettingPanel setup && LightSpreadRunning(setup))
            {
                return true;
            }
            return UiTransition(ui) || ScreenChange.Running();
        }

        public static bool IsInputDelayActive()
        {
            return FirstInputEntered(Stage);
        }

        public static Awaiting GetAwaiting()
        {
            if (!InBattleScene())
            {
                return Awaiting.NotInBattle;
            }
            StageController stage = Stage;
            StageController.StagePhase phase = stage.Phase;
            BattleManagerUI ui = SceneObjects.Singleton<BattleManagerUI>();
            if (ui.ui_battleStory != null && ui.ui_battleStory.isRunning)
            {
                return Awaiting.StoryDialog;
            }
            if (phase == StageController.StagePhase.EndBattle || phase == StageController.StagePhase.EndBattle2)
            {
                // The end banners animate first and only then accept a click; until then there's nothing to do.
                return InputActions.BattleEndBannerWaiting() ? Awaiting.BattleOver : Awaiting.Busy;
            }
            if (SceneObjects.Singleton<UI.UIPopupWindowManager>() != null && SceneObjects.Singleton<UI.UIPopupWindowManager>().AllCheckOpen())
            {
                return Awaiting.Popup;
            }
            if (ui.ui_levelup != null && ui.ui_levelup.IsEnabled)
            {
                if (GetEmotionCandidates().Count > 0)
                {
                    return Awaiting.EmotionCard;
                }
                if (GetEgoCandidates().Count > 0)
                {
                    return Awaiting.FloorEgo;
                }
                if (IsWaitingForEmotionTarget())
                {
                    return Awaiting.EmotionTarget;
                }
                return Awaiting.Busy;
            }
            if (phase == StageController.StagePhase.RoundStartPhase_System && CalledRoundStartSystem(stage))
            {
                return Awaiting.RollSpeedDice;
            }
            if (phase == StageController.StagePhase.ApplyLibrarianCardPhase)
            {
                return Awaiting.AssignCards;
            }
            return Awaiting.Busy;
        }

        /// <summary>The abnormality page choices still open, in on-screen order.</summary>
        public static List<EmotionPassiveCardUI> GetEmotionCandidates()
        {
            var list = new List<EmotionPassiveCardUI>();
            LevelUpUI levelUp = SceneObjects.Singleton<BattleManagerUI>().ui_levelup;
            if (levelUp.candidates == null)
            {
                return list;
            }
            foreach (EmotionPassiveCardUI c in levelUp.candidates)
            {
                if (c != null && c.gameObject.activeSelf && c.Card != null && !PassiveDoneSelect(c))
                {
                    list.Add(c);
                }
            }
            return list;
        }

        /// <summary>The floor E.G.O page choices still open, in on-screen order.</summary>
        public static List<BattleDiceCardUI> GetEgoCandidates()
        {
            var list = new List<BattleDiceCardUI>();
            LevelUpUI levelUp = SceneObjects.Singleton<BattleManagerUI>().ui_levelup;
            if (levelUp.egoSlotList == null || levelUp.selectedCard)
            {
                return list;
            }
            foreach (BattleDiceCardUI c in levelUp.egoSlotList)
            {
                if (c != null && c.gameObject.activeSelf && c.EgoXmlData != null)
                {
                    list.Add(c);
                }
            }
            return list;
        }

        public static bool IsWaitingForEmotionTarget()
        {
            LevelUpUI levelUp = SceneObjects.Singleton<BattleManagerUI>().ui_levelup;
            if (!NeedUnitSelection(levelUp) || LevelUpSelectedCard(levelUp) == null)
            {
                return false;
            }
            // LevelUpUI shows the per-librarian selectors 0.1s after the pick (OnSelectRoutine). Until then, picking a
            // target would apply the page and then have that routine re-open the selectors over a closed panel.
            return BattleObjectManager.instance.GetAliveList(Faction.Player)
                .Exists(u => u.view != null && u.view.abCardSelector != null && u.view.abCardSelector.isInitialized);
        }

        public static EmotionCardXmlInfo PendingEmotionCard()
        {
            return LevelUpSelectedCard(SceneObjects.Singleton<BattleManagerUI>().ui_levelup);
        }

        public static BattleUnitModel FindUnit(int id)
        {
            List<BattleUnitModel> found = BattleObjectManager.instance.GetList(u => u.id == id);
            return found.Count > 0 ? found[0] : null;
        }

        /// <summary>Every page the librarian could put on a speed die right now: hand, personal E.G.O, floor E.G.O.</summary>
        public static List<BattleDiceCardModel> PlayableSources(BattleUnitModel unit, out List<BattleDiceCardModel> floorEgo)
        {
            var cards = new List<BattleDiceCardModel>(unit.allyCardDetail.GetHand());
            if (unit.personalEgoDetail.ExistsCard())
            {
                cards.AddRange(unit.personalEgoDetail.GetHand());
            }
            floorEgo = new List<BattleDiceCardModel>();
            // Same exclusion as BattleUnitCardsInHandUI: this key page can't use floor E.G.O.
            if (unit.Book.GetBookClassInfoId() != 250022)
            {
                foreach (BattleDiceCardModel c in Singleton<SpecialCardListModel>.Instance.GetHand())
                {
                    floorEgo.Add(c);
                }
            }
            return cards;
        }

        /// <summary>
        /// Can unit (whose die is dieIndex) play card at all? Mirrors BattleDiceCardUI.GetClickableState: E.G.O
        /// cool-down, light, emotion level, card scripts. Returns null when playable, else the reason.
        /// </summary>
        public static string WhyNotPlayable(BattleUnitModel unit, BattleDiceCardModel card, int dieIndex)
        {
            if (unit.turnState == BattleUnitTurnState.BREAK)
            {
                return "librarian is staggered";
            }
            if (card.XmlData.IsFloorEgo() && !Singleton<SpecialCardListModel>.Instance.ExistEgoCardHand(card))
            {
                return "floor E.G.O page is still cooling down";
            }
            int previousOrder = unit.cardOrder;
            unit.cardOrder = dieIndex;
            bool available;
            try
            {
                // CheckCardAvailable credits back the cost of the page already on cardOrder's die, like the UI.
                available = unit.CheckCardAvailable(card);
            }
            finally
            {
                unit.cardOrder = previousOrder;
            }
            if (!available)
            {
                // The UI only greys the page out (light, emotion level, the page's own script...); no reason is shown.
                return "the game won't let it be played now (it's greyed out)";
            }
            return null;
        }

        /// <summary>
        /// Can actor's card target targetDie of target? Mirrors SpeedDiceUI.OnClickSpeedDice: IsTargetableUnit plus
        /// CheckBlockDice (untargetable units, and the "last die" rule some bosses have).
        /// </summary>
        public static bool CanTarget(BattleDiceCardModel card, BattleUnitModel actor, BattleUnitModel target, int targetDie)
        {
            if (target.IsDead() || targetDie < 0 || targetDie >= target.speedDiceResult.Count)
            {
                return false;
            }
            if (!BattleUnitModel.IsTargetableUnit(card, actor, target, targetDie))
            {
                return false;
            }
            if (!target.IsTargetable(null))
            {
                return false;
            }
            return !(targetDie == target.speedDiceResult.Count - 1 && !target.IsTargetable_theLast());
        }

        /// <summary>Units this card can target at all (any die), like BattleDiceCardUI.CheckTargetable.</summary>
        public static List<BattleUnitModel> TargetableUnits(BattleDiceCardModel card, BattleUnitModel actor)
        {
            var list = new List<BattleUnitModel>();
            foreach (BattleUnitModel u in BattleObjectManager.instance.GetAliveList(false))
            {
                if (u == actor && !card.IsTargetableSelf())
                {
                    continue;
                }
                for (int d = 0; d < u.speedDiceResult.Count; d++)
                {
                    if (CanTarget(card, actor, u, d))
                    {
                        list.Add(u);
                        break;
                    }
                }
            }
            return list;
        }

        /// <summary>The same per-frame UI refresh StageController.SetAutoCardForPlayer does after changing slots.</summary>
        public static void RefreshCardUi()
        {
            BattleManagerUI ui = SceneObjects.Singleton<BattleManagerUI>();
            UnityEngine.Object selectedAllyDice = ui.selectedAllyDice;
            ui.ui_TargetArrow.UpdateTargetList();
            ui.ui_emotionInfoBar.UpdateCardsStateUI();
            ui.ui_unitInformationPlayer.ReleaseSelectedCard();
            ui.ui_unitInformationPlayer.CloseUnitInformation(true, -1);
            ui.ui_unitCardsInHand.OnPointerOverInSpeedDice = null;
            ui.ui_unitCardsInHand.SetToDefault();
            if (selectedAllyDice != null)
            {
                BattleUIInputController.Instance.ResetCharacterCursor(false, true);
            }
        }

        public static bool IsAreaCard(BattleDiceCardModel card)
        {
            CardRange r = card.GetSpec().Ranged;
            return r == CardRange.FarArea || r == CardRange.FarAreaEach;
        }

        private sealed class HandleBox
        {
            public readonly int Value;

            public HandleBox(int value)
            {
                Value = value;
            }
        }
    }
}

using System;
using HarmonyLib;
using Sound;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The battle mechanics that run on real time while the player assigns pages (StageController.OnFixedUpdate
    /// calls OnFixedUpdateInWaitPhase only in ApplyLibrarianCardPhase): The Price of Silence's and the Time page's
    /// 30-second clock, and Today's Shy Look's changing faces.
    /// </summary>
    internal static class TimedMechanics
    {
        private const float ClockSeconds = 30f;

        private static readonly AccessTools.FieldRef<PassiveAbility_902011, float> SilenceElapsed =
            AccessTools.FieldRefAccess<PassiveAbility_902011, float>("_elapsed");

        private static readonly AccessTools.FieldRef<PassiveAbility_902011, bool> SilenceOver =
            AccessTools.FieldRefAccess<PassiveAbility_902011, bool>("_bTimeLimitOvered");

        private static readonly AccessTools.FieldRef<EmotionCardAbility_silence1, float> TimeElapsed =
            AccessTools.FieldRefAccess<EmotionCardAbility_silence1, float>("_elapsed");

        private static readonly AccessTools.FieldRef<EmotionCardAbility_silence1, bool> TimeOver =
            AccessTools.FieldRefAccess<EmotionCardAbility_silence1, bool>("_bTimeLimitOvered");

        private static readonly AccessTools.FieldRef<EmotionCardAbility_silence1, bool> TimeRolled =
            AccessTools.FieldRefAccess<EmotionCardAbility_silence1, bool>("rolled");

        private static readonly AccessTools.FieldRef<PassiveAbility_301011, int> ShyFace =
            AccessTools.FieldRefAccess<PassiveAbility_301011, int>("_curFaceIdx");

        private static readonly AccessTools.FieldRef<PassiveAbility_305111, ShyLookTodayFinalMapManager> ShyFinalMap =
            AccessTools.FieldRefAccess<PassiveAbility_305111, ShyLookTodayFinalMapManager>("_map");

        private static readonly AccessTools.FieldRef<EmotionCardAbility_shyLook, int> ShyPageFace =
            AccessTools.FieldRefAccess<EmotionCardAbility_shyLook, int>("_currentFace");

        private static readonly AccessTools.FieldRef<EmotionCardAbility_shyLook, float> ShyPageElapsed =
            AccessTools.FieldRefAccess<EmotionCardAbility_shyLook, float>("elap");

        private static readonly AccessTools.FieldRef<ShyLookTodayFinalMapManager, float> ShyFinalMapElapsed =
            AccessTools.FieldRefAccess<ShyLookTodayFinalMapManager, float>("_elapsedUpdateFace");

        private static readonly AccessTools.FieldRef<ShyLookTodayFinalMapManager, bool> ShyFinalMapUpdating =
            AccessTools.FieldRefAccess<ShyLookTodayFinalMapManager, bool>("_bUpdateFace");

        private static bool Assigning()
        {
            StageController stage = Singleton<StageController>.Instance;
            return stage != null && stage.Phase == StageController.StagePhase.ApplyLibrarianCardPhase;
        }

        /// <summary>
        /// Seconds left on the clock drawn while pages are assigned (the soonest, if both run), or -1 when no clock
        /// runs. When it reaches 0 the game starts combat with the pages assigned so far.
        /// </summary>
        public static double TimeLeft()
        {
            if (!Assigning())
            {
                return -1;
            }
            float best = float.MaxValue;
            foreach (BattleUnitModel u in BattleObjectManager.instance.GetAliveList(false))
            {
                foreach (PassiveAbilityBase p in u.passiveDetail.PassiveList)
                {
                    // PassiveAbility_902011.OnFixedUpdateInWaitPhase: Time Stop (BattleUnitBuf_Silence_StopTime) halts it.
                    if (p is PassiveAbility_902011 silence && !silence.destroyed && !SilenceOver(silence) && !TimeStopped(u))
                    {
                        best = Math.Min(best, ClockSeconds - SilenceElapsed(silence));
                    }
                }
                foreach (BattleEmotionCardModel card in u.emotionDetail.GetSelectedCardList())
                {
                    foreach (EmotionCardAbilityBase a in card.GetAbilityList())
                    {
                        if (a is EmotionCardAbility_silence1 time && TimeRolled(time) && !TimeOver(time))
                        {
                            best = Math.Min(best, ClockSeconds - TimeElapsed(time));
                        }
                    }
                }
            }
            return best == float.MaxValue ? -1 : Math.Round(Math.Max(0f, best), 1);
        }

        private static bool TimeStopped(BattleUnitModel u)
        {
            BattleUnitBuf stop = u.bufListDetail.GetActivatedBufList().Find(b => b is BattleUnitBuf_Silence_StopTime);
            return stop != null && !stop.IsDestroyed();
        }

        /// <summary>
        /// Today's Shy Look's current face, 0 to 4 as the board above it orders them, or null for other units:
        /// PassiveAbility_301011 (its abnormality battle) and PassiveAbility_305111 (Hod's Realization, whose face the
        /// map keeps).
        /// </summary>
        public static int? EnemyFace(BattleUnitModel u)
        {
            foreach (PassiveAbilityBase p in u.passiveDetail.PassiveList)
            {
                if (p is PassiveAbility_301011 shy && !shy.destroyed)
                {
                    return ShyFace(shy);
                }
                if (p is PassiveAbility_305111 final && !final.destroyed && ShyFinalMap(final) != null)
                {
                    return ShyFinalMap(final).Face;
                }
            }
            return null;
        }

        /// <summary>The face on a librarian's Today's Shy Look abno page (EmotionCardAbility_shyLook), 0 to 4, or null.</summary>
        public static int? PageFaceOf(BattleEmotionCardModel card)
        {
            foreach (EmotionCardAbilityBase a in card.GetAbilityList())
            {
                if (a is EmotionCardAbility_shyLook shy)
                {
                    return ShyPageFace(shy);
                }
            }
            return null;
        }

        /// <summary>The first living librarian's Today's Shy Look abno page ("Look of the Day"), or null.</summary>
        public static EmotionCardAbility_shyLook LookOfTheDay()
        {
            foreach (BattleUnitModel u in BattleObjectManager.instance.GetAliveList(Faction.Player))
            {
                foreach (BattleEmotionCardModel card in u.emotionDetail.GetSelectedCardList())
                {
                    foreach (EmotionCardAbilityBase a in card.GetAbilityList())
                    {
                        if (a is EmotionCardAbility_shyLook shy)
                        {
                            return shy;
                        }
                    }
                }
            }
            return null;
        }

        /// <summary>The living Today's Shy Look (its abnormality battle or Hod's Realization), or null.</summary>
        public static BattleUnitModel ShyLookEnemy()
        {
            foreach (BattleUnitModel u in BattleObjectManager.instance.GetAliveList(Faction.Enemy))
            {
                if (EnemyFace(u).HasValue)
                {
                    return u;
                }
            }
            return null;
        }

        public static int PageFace(EmotionCardAbility_shyLook page)
        {
            return ShyPageFace(page);
        }

        public static float PageElapsed(EmotionCardAbility_shyLook page)
        {
            return ShyPageElapsed(page);
        }

        /// <summary>Hod's Realization's map, when this unit is its Today's Shy Look; null in the abnormality battle.</summary>
        public static ShyLookTodayFinalMapManager FinalMap(BattleUnitModel u)
        {
            foreach (PassiveAbilityBase p in u.passiveDetail.PassiveList)
            {
                if (p is PassiveAbility_305111 final && !final.destroyed)
                {
                    return ShyFinalMap(final);
                }
            }
            return null;
        }

        /// <summary>Seconds since the Realization map last changed its face.</summary>
        public static float FinalMapElapsed(ShyLookTodayFinalMapManager map)
        {
            return ShyFinalMapElapsed(map);
        }

        /// <summary>
        /// Whether the Realization map still changes its face: from OnRoundStart until OnStartBattle
        /// (PassiveAbility_305111), which comes some frames after combat is confirmed.
        /// </summary>
        public static bool FinalMapUpdating(ShyLookTodayFinalMapManager map)
        {
            return ShyFinalMapUpdating(map);
        }

        /// <summary>
        /// The Price of Silence punishes Esc and F1 while its clock runs (PassiveAbility_902011.OnFixedUpdateInWaitPhase
        /// reads the keys directly): every living librarian takes a quarter of their max HP. The escape and
        /// open_manual tools don't press keys, so they apply the same penalty. Returns whether it applied.
        /// </summary>
        public static bool ApplyKeyPenalty()
        {
            if (GameAccess.SceneName() != "battle" || !Assigning() || BattleObjectManager.instance == null)
            {
                return false;
            }
            foreach (BattleUnitModel u in BattleObjectManager.instance.GetAliveList(false))
            {
                foreach (PassiveAbilityBase p in u.passiveDetail.PassiveList)
                {
                    if (p is PassiveAbility_902011 silence && !silence.destroyed && !SilenceOver(silence) && !TimeStopped(u))
                    {
                        foreach (BattleUnitModel librarian in BattleObjectManager.instance.GetAliveList(Faction.Player))
                        {
                            librarian.TakeDamage(Mathf.RoundToInt(librarian.MaxHp * 0.25f), DamageType.Passive, u, KeywordBuf.None);
                        }
                        SceneObjects.Singleton<BattleManagerUI>().ui_unitListInfoSummary.UpdateCharacterProfileAll();
                        SceneObjects.Singleton<SoundEffectManager>().PlayClip("Creature/Clock_StopCard", false, 1f, null);
                        return true;
                    }
                }
            }
            return false;
        }
    }
}

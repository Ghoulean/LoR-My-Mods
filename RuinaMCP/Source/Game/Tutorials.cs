using System.Collections.Generic;
using HarmonyLib;
using BattleCharacterProfile;
using LOR_BattleUnit_UI;
using RuinaMCP.Mcp;
using TMPro;
using UI;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The game's first-time tutorials, which it shows by itself (once per save, flags in PlayHistory):
    /// - panels (UITutorialAutoAlarmTemplate): a sequence of phases over the screen; a click on the panel shows the
    ///   next phase (PointerClickForTutorial), and after the last it closes and may start the next step;
    /// - hints (UIAutoTooltipSlot, opened by UIMainAutoTooltipManager): a titled box pointing at a control;
    /// - manual pages (UIManualPanel.OpenTutorialManual): manual pages shown alone, a click turns the page;
    /// - battle steps (BattleTutorialManagerUI): the first reception's walk-through waits for the player to click
    ///   their speed die, a page, an enemy's speed die, then start combat; the first abnormality battle waits for a
    ///   click on the abnormality.
    /// </summary>
    internal static class Tutorials
    {
        /// <summary>A tutorial panel that a click moves on, unless a battle step is what the game waits for.</summary>
        public static UITutorialAutoAlarmTemplate ActivePanel()
        {
            if (BattleStep() != null)
            {
                return null;
            }
            foreach (UITutorialAutoAlarmTemplate t in SceneObjects.All<UITutorialAutoAlarmTemplate>())
            {
                if (t.gameObject.activeInHierarchy)
                {
                    return t;
                }
            }
            return null;
        }

        /// <summary>What the battle walk-through waits for, or null.</summary>
        public static string BattleStep()
        {
            BattleTutorialManagerUI m = SceneObjects.Singleton<BattleTutorialManagerUI>();
            if (m == null || GameAccess.SceneName() != "battle")
            {
                return null;
            }
            if (m.IsRunningCreatureTutorial && m.onSelectEnemyFuncForCreatureTutorial != null)
            {
                int? id = AbnormalityElementId(m.BloodBathEnemyID);
                return (id != null ? "click {\"id\": " + id + "} on the abnormality's portrait to observe it"
                        : "Click the abnormality's portrait (a 'Unit' element in get_screen) with click to observe it")
                    + ". The game ignores start_combat until then.";
            }
            if (!m.IsRunningTutorial)
            {
                return null;
            }
            SpeedDiceUI ownDie = Traverse.Create(m).Field("speeddice").GetValue<SpeedDiceUI>();
            if (ownDie != null && ownDie.selectFuncForTutorial != null)
            {
                return "Click your librarian's speed die (a 'Speed die' element in get_screen), or play_card, which does the whole selection.";
            }
            if (m.selectCardFuncForTutorial != null)
            {
                return "Click a page in the hand, or play_card.";
            }
            if (m.selectEnemySpeedDiceFuncForTutorial != null)
            {
                return "Click an enemy's speed die to target it with the selected page, or play_card.";
            }
            if (m.endFuncForTutorial != null)
            {
                return "start_combat (the start button) ends the walk-through.";
            }
            return null;
        }

        private static int? _abnormalityId;
        private static float _abnormalityIdAt = -10f;

        /// <summary>
        /// The click element of the abnormality's portrait (BattleCharacterProfileUI, whose OnClick tells the
        /// creature tutorial it was observed), as get_screen would number it. Looked up at most once a second: it
        /// lists the clickable elements, which costs a few milliseconds in a battle.
        /// </summary>
        private static int? AbnormalityElementId(int enemyId)
        {
            if (Time.unscaledTime - _abnormalityIdAt < 1f)
            {
                return _abnormalityId;
            }
            _abnormalityIdAt = Time.unscaledTime;
            _abnormalityId = null;
            foreach (UiDriver.Element e in UiDriver.FindClickable())
            {
                BattleCharacterProfileUI profile = e.Go.GetComponentInParent<BattleCharacterProfileUI>();
                if (profile != null && profile.UnitModel != null && profile.UnitModel.UnitData.unitData.EnemyUnitId == enemyId)
                {
                    _abnormalityId = GameAccess.HandleOf(e.Go);
                    break;
                }
            }
            return _abnormalityId;
        }

        /// <summary>
        /// play_card places a page without the clicks the walk-through listens for; call what those clicks would
        /// have called, in their order, so the walk-through moves to its next step.
        /// </summary>
        public static void AfterPlayCard()
        {
            BattleTutorialManagerUI m = SceneObjects.Singleton<BattleTutorialManagerUI>();
            if (m == null || !m.IsRunningTutorial)
            {
                return;
            }
            SpeedDiceUI ownDie = Traverse.Create(m).Field("speeddice").GetValue<SpeedDiceUI>();
            if (ownDie != null && ownDie.selectFuncForTutorial != null)
            {
                ownDie.selectFuncForTutorial();
            }
            m.selectCardFuncForTutorial?.Invoke();
            m.selectEnemySpeedDiceFuncForTutorial?.Invoke();
        }

        /// <summary>Why start_combat can't start now because of a tutorial, or null.</summary>
        public static string BlocksCombatStart()
        {
            BattleTutorialManagerUI m = SceneObjects.Singleton<BattleTutorialManagerUI>();
            if (m == null)
            {
                return null;
            }
            if (m.IsRunningCreatureTutorial)
            {
                return "The abnormality tutorial waits: " + (BattleStep() ?? "finish its steps first (see 'tutorial' in the state).");
            }
            if (m.IsRunningTutorial && m.endFuncForTutorial == null)
            {
                return "The battle walk-through hasn't reached its start step (the game would ask whether to quit it). It waits: "
                    + (BattleStep() ?? "click through its panel (continue_tutorial).");
            }
            return null;
        }

        public static bool HasHints()
        {
            return Hints().Count > 0;
        }

        private static List<object> Hints()
        {
            var hints = new List<object>();
            foreach (UIAutoTooltipSlot slot in SceneObjects.All<UIAutoTooltipSlot>())
            {
                if (!slot.gameObject.activeInHierarchy || !slot.IsOpened())
                {
                    continue;
                }
                Traverse t = Traverse.Create(slot);
                string title = StateReader.Clean(t.Field("tooltipName").GetValue<TextMeshProUGUI>()?.text);
                string text = StateReader.Clean(t.Field("tooltipDesc").GetValue<TextMeshProUGUI>()?.text);
                if (title.Length > 0 || text.Length > 0)
                {
                    hints.Add(new JsonObject { { "title", title }, { "text", text } });
                }
            }
            return hints;
        }

        /// <summary>The tutorial on screen, or null.</summary>
        public static JsonObject Read()
        {
            var result = new JsonObject();
            UITutorialAutoAlarmTemplate panel = ActivePanel();
            if (panel != null)
            {
                result["panel"] = Clean(panel.name);
                result["next"] = "continue_tutorial (or a click on the panel) shows its next step.";
            }
            JsonObject page = Manual.TutorialPage();
            if (page != null)
            {
                result["manual_page"] = page;
                result["next"] = "continue_tutorial (or a click on the page) turns it; the last page closes the tutorial.";
            }
            string step = BattleStep();
            if (step != null)
            {
                result["waiting_for"] = step;
            }
            List<object> hints = Hints();
            if (hints.Count > 0)
            {
                result["hints"] = hints;
                if (!result.ContainsKey("next") && !result.ContainsKey("waiting_for"))
                {
                    result["next"] = "The hints are reminders the game keeps on screen. Nothing waits for a click, and "
                        + "continue_tutorial has nothing to do.";
                }
            }
            return result.Count > 0 ? result : null;
        }

        /// <summary>A click on the tutorial panel or tutorial manual page.</summary>
        public static JsonObject Continue()
        {
            UITutorialAutoAlarmTemplate panel = ActivePanel();
            if (panel != null)
            {
                panel.PointerClickForTutorial();
                return new JsonObject { { "ok", true }, { "tutorial", Read() } };
            }
            if (Manual.TurnTutorialPage())
            {
                return new JsonObject { { "ok", true }, { "tutorial", Read() } };
            }
            string step = BattleStep();
            throw new ToolException(step != null
                ? "No tutorial panel waits for a click. The tutorial waits: " + step
                : "No tutorial panel or tutorial manual page is open.");
        }

        private static string Clean(string objectName)
        {
            return objectName.Replace("[Prefab]", "").Replace("(Clone)", "").Trim();
        }
    }
}

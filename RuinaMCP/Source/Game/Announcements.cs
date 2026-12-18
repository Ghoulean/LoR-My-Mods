using System.Collections.Generic;
using HarmonyLib;
using LOR_DiceSystem;
using RuinaMCP.Mcp;
using TMPro;
using UI;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Full-screen library announcements that a click moves on: a floor opening (UIFloorOpenPopUpPanel), a floor's
    /// Realization level up (UILevelUpPanel), the abnormality and E.G.O pages a Realization gives
    /// (UIGetAbnormalityPanel) and the library's chapter level up (UILibraryLevelUpPanel). They aren't in the
    /// popup window manager's list, so the state reads them here and advance dismisses them with each panel's own
    /// click handler. The floor and level-up panels take two clicks: the first reveals what was gained.
    /// </summary>
    internal static class Announcements
    {
        private static Component Active(out string kind)
        {
            kind = null;
            Component panel = Shown<UIGetAbnormalityPanel>();
            if (panel != null)
            {
                kind = "abnormality_pages";
                return panel;
            }
            panel = Shown<UILevelUpPanel>();
            if (panel != null)
            {
                kind = "floor_realization_level_up";
                return panel;
            }
            panel = Shown<UIFloorOpenPopUpPanel>();
            if (panel != null)
            {
                kind = "floor_opened";
                return panel;
            }
            panel = Shown<UILibraryLevelUpPanel>();
            if (panel != null)
            {
                kind = "library_level_up";
                return panel;
            }
            return null;
        }

        private static T Shown<T>() where T : Component
        {
            foreach (T panel in SceneObjects.All<T>())
            {
                if (panel.gameObject.activeInHierarchy)
                {
                    return panel;
                }
            }
            return null;
        }

        public static bool Open()
        {
            return Active(out _) != null;
        }

        /// <summary>The announcement on screen, its texts in reading order, or null.</summary>
        public static JsonObject Read()
        {
            Component panel = Active(out string kind);
            if (panel == null)
            {
                return null;
            }
            List<object> texts = PanelTexts(panel, 0.01f);
            if (texts.Count == 0)
            {
                // The panel fades in (the library level up's chapter title takes a moment): report the text it is
                // fading in rather than nothing.
                texts = PanelTexts(panel, -1f);
            }
            var result = new JsonObject { { "kind", kind }, { "texts", texts } };
            if (panel is UIGetAbnormalityPanel pages)
            {
                // Its cards appear one by one through an animation event, so the texts on screen may lack some:
                // list them from the data the panel draws them from (UIGetAbnormalityPanel.SetData).
                Traverse t = Traverse.Create(pages);
                LibraryFloorModel floor = t.Field("currentFloor").GetValue<LibraryFloorModel>();
                if (floor != null)
                {
                    int level = t.Field("isbinahhokmacompletecheck").GetValue<bool>() ? floor.Level - 1 : floor.Level;
                    List<EmotionCardXmlInfo> cards = Singleton<EmotionCardXmlList>.Instance.GetDataListByLevel(floor.Sephirah, level);
                    result["pages"] = cards != null ? cards.ConvertAll(c => (object)StateReader.EmotionCardJson(c)) : new List<object>();
                    if (t.Field("isShowEgo").GetValue<bool>())
                    {
                        List<DiceCardXmlInfo> ego = Singleton<EmotionEgoXmlList>.Instance.GetEgoCardList(floor.Sephirah);
                        result["ego_pages"] = ego != null ? ego.ConvertAll(c => (object)StateReader.CardXmlJson(c)) : new List<object>();
                    }
                }
            }
            result["next"] = "advance moves it on (some take two: the first reveals what was gained).";
            return result;
        }

        private static List<object> PanelTexts(Component panel, float minAlpha)
        {
            var texts = new List<object>();
            var seen = new HashSet<string>();
            foreach (TMP_Text t in panel.GetComponentsInChildren<TMP_Text>(false))
            {
                string s = StateReader.Clean(t.text);
                if (s.Length > 0 && t.isActiveAndEnabled && t.alpha > minAlpha && seen.Add(s))
                {
                    texts.Add(s);
                }
            }
            return texts;
        }

        /// <summary>One click on the announcement, as clicking the screen does.</summary>
        public static string Advance()
        {
            Component panel = Active(out string kind);
            switch (panel)
            {
                case UIGetAbnormalityPanel pages:
                    pages.PointerClickButton();
                    break;
                case UILevelUpPanel levelUp:
                    levelUp.OnClickLevelupPanel();
                    break;
                case UIFloorOpenPopUpPanel floorOpen:
                    floorOpen.OnClickLevelupPanel();
                    break;
                case UILibraryLevelUpPanel library:
                    library.OnClickLevelupPanel();
                    break;
                default:
                    return null;
            }
            return "advanced the " + kind.Replace('_', ' ') + " announcement";
        }

        /// <summary>The label for an announcement's click target, which is only an object name ("Frames").</summary>
        public static string LabelFor(GameObject go)
        {
            Component panel = Active(out string kind);
            if (panel == null || !go.transform.IsChildOf(panel.transform))
            {
                return null;
            }
            return "Continue | " + kind.Replace('_', ' ') + " (advance does the same)";
        }
    }
}

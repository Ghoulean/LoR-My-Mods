using System;
using System.Collections.Generic;
using System.Text;
using RuinaMCP.Mcp;
using TMPro;
using UI;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The game manual (F1, UIManualPanel). Its topics are three levels of buttons (UIManualTitleButton,
    /// UIManualSubtitleButton, UIManualSubsubTitleButton); each last-level button shows one page
    /// (UIManualContentPanel.ShowContents). The game hides topics the player hasn't reached yet
    /// (UIManualPanel.SetButtonsByCondition), so the tools list only the buttons the open manual shows.
    /// </summary>
    internal static class Manual
    {
        private static UIManualPanel OpenPanel()
        {
            UIManualPanel panel = UIManualPanel.instance;
            return panel != null && panel.IsOpened() ? panel : null;
        }

        /// <summary>F1: opens the manual, as the game's hotkey does (not on the title screen).</summary>
        public static JsonObject Open()
        {
            if (GameAccess.SceneName() == "title" || GameAccess.SceneName() == "opening")
            {
                throw new ToolException("The game doesn't open the manual on the title screen.");
            }
            if (OpenPanel() != null)
            {
                return Read(null);
            }
            if (Flow.PopupOpen() || Flow.Overlay() != null)
            {
                throw new ToolException("Close the open popup or window first.");
            }
            SceneObjects.Singleton<UIPopupWindowManager>().OpenUI(UIPopupType.Manual);
            return Read(null);
        }

        public static JsonObject Close()
        {
            if (OpenPanel() == null)
            {
                throw new ToolException("The manual isn't open.");
            }
            if (InTutorialMode())
            {
                // A tutorial page closes through its own cancel (UIManualContentPanel.OnCancel), which runs what the
                // tutorial does next (the abnormality tutorial continues with its passive panel).
                UIManualContentPanel.instance.OnCancel();
                return new JsonObject { { "ok", true } };
            }
            SceneObjects.Singleton<UIPopupWindowManager>().CloseUI(UIPopupType.Manual);
            return new JsonObject { { "ok", true } };
        }

        /// <summary>Whether the game opened the manual's pages alone, as a tutorial (UIManualPanel.OpenTutorialManual).</summary>
        private static bool InTutorialMode()
        {
            return OpenPanel() != null && UIManualContentPanel.instance != null && UIManualContentPanel.instance._isonlycontentpanel;
        }

        private static UIManualScreenPage CurrentPage()
        {
            return UIManualContentPanel.instance == null ? null
                : HarmonyLib.Traverse.Create(UIManualContentPanel.instance).Field("currentPage").GetValue<UIManualScreenPage>();
        }

        /// <summary>The page a tutorial shows: its topic, title and text; null when the manual isn't a tutorial.</summary>
        internal static JsonObject TutorialPage()
        {
            UIManualScreenPage page = InTutorialMode() ? CurrentPage() : null;
            return page == null || !page.gameObject.activeInHierarchy ? null : PageJson(page);
        }

        private static JsonObject PageJson(UIManualScreenPage page)
        {
            // A page's own id counts from 0; the manual's buttons (and get_manual's topics) from 1.
            UIManualContentId id = page.currentid;
            string topic = (id.titleid + 1) + "." + (id.subtitleid + 1) + "." + (id.subsubtitleid + 1);
            var lines = new List<string>();
            foreach (string line in PageText(page.gameObject).Split('\n'))
            {
                if (line.Trim().Length > 0)
                {
                    lines.Add(line.Trim());
                }
            }
            string text = string.Join("\n", lines.ToArray());
            int cut = text.IndexOf('\n');
            return new JsonObject
            {
                { "topic", topic },
                { "title", cut > 0 ? text.Substring(0, cut) : text },
                { "text", cut > 0 ? text.Substring(cut + 1) : "" },
                { "tools", ToolsFor(topic) },
            };
        }

        /// <summary>A click on the tutorial page (UIManualScreenPage.OnSubmit): the next page, or the end.</summary>
        internal static bool TurnTutorialPage()
        {
            UIManualScreenPage page = InTutorialMode() ? CurrentPage() : null;
            if (page == null)
            {
                return false;
            }
            page.OnSubmit();
            return true;
        }

        /// <summary>Without a topic, the topics the manual lists; with one ("title.subtitle.page"), that page's text.</summary>
        public static JsonObject Read(string topic)
        {
            if (OpenPanel() == null)
            {
                throw new ToolException("The manual isn't open. open_manual opens it.");
            }
            UIManualPopup buttons = UIManualPopup.instance;
            var hiddenContainers = new HashSet<GameObject>();
            foreach (UIManualButtonSlot b in buttons.GetComponentsInChildren<UIManualButtonSlot>(true))
            {
                if (b.ob_content != null)
                {
                    hiddenContainers.Add(b.ob_content);
                }
            }
            if (string.IsNullOrEmpty(topic) && InTutorialMode())
            {
                return new JsonObject
                {
                    { "showing", TutorialPage() },
                    { "next", "The game shows this page as a tutorial: continue_tutorial (or a click on the page) turns it; close_manual ends it. get_manual with a topic still reads any page." },
                };
            }
            if (string.IsNullOrEmpty(topic))
            {
                var titles = new List<object>();
                foreach (UIManualTitleButton t in buttons.titleButtons)
                {
                    if (!Shown(t, buttons, hiddenContainers))
                    {
                        continue;
                    }
                    var subtitles = new List<object>();
                    foreach (UIManualSubtitleButton s in t.buttons)
                    {
                        if (!Shown(s, buttons, hiddenContainers))
                        {
                            continue;
                        }
                        var pages = new List<object>();
                        foreach (UIManualSubsubTitleButton p in s.buttons)
                        {
                            if (Shown(p, buttons, hiddenContainers))
                            {
                                string id = t.Id + "." + s.Id + "." + p.Id;
                                pages.Add(new JsonObject { { "topic", id }, { "title", Title(p) }, { "tools", ToolsFor(id) } });
                            }
                        }
                        subtitles.Add(new JsonObject { { "title", Title(s) }, { "pages", pages } });
                    }
                    titles.Add(new JsonObject { { "title", Title(t) }, { "sections", subtitles } });
                }
                return new JsonObject { { "manual", titles }, { "next", "get_manual with a page's 'topic' returns its text." } };
            }
            string[] parts = topic.Split('.');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int ti) || !int.TryParse(parts[1], out int si) || !int.TryParse(parts[2], out int pi))
            {
                throw new ToolException("topic must look like '2.1.3', as get_manual lists it.");
            }
            UIManualTitleButton title = buttons.titleButtons.Find(b => b.Id == ti && Shown(b, buttons, hiddenContainers));
            UIManualSubtitleButton section = title?.buttons.Find(b => b.Id == si && Shown(b, buttons, hiddenContainers));
            UIManualSubsubTitleButton page = section?.buttons.Find(b => b.Id == pi && Shown(b, buttons, hiddenContainers));
            if (page == null)
            {
                throw new ToolException("The manual lists no topic " + topic + ". get_manual without a topic lists them.");
            }
            List<ManualTitle> data = UIManualContentPanel.instance.ManualContentData;
            if (ti - 1 >= data.Count || si - 1 >= data[ti - 1].subtitles.Count)
            {
                throw new ToolException("The manual has no content for topic " + topic + ".");
            }
            UIManualScreenPage[] screens = data[ti - 1].subtitles[si - 1].ob.GetComponentsInChildren<UIManualScreenPage>(true);
            if (pi - 1 >= screens.Length)
            {
                throw new ToolException("The manual has no content for topic " + topic + ".");
            }
            return new JsonObject
            {
                { "topic", topic },
                { "title", Title(title) + " / " + Title(section) + " / " + Title(page) },
                { "text", PageText(screens[pi - 1].gameObject) },
                { "tools", ToolsFor(topic) },
            };
        }

        // The tools that act on what each manual topic explains, by page ("2.3.1") or else by section ("2.3").
        private static readonly Dictionary<string, string[]> TopicTools = new Dictionary<string, string[]>
        {
            { "1.1", new[] { "get_receptions", "get_inventory", "send_invitation" } },
            { "1.2", new[] { "get_receptions", "get_inventory", "send_invitation" } },
            { "2.1", new[] { "choose_reception_floor", "set_reception_librarians", "set_reception_view", "open_reception_editor", "get_guest", "start_reception" } },
            { "2.2", new[] { "get_combat_page", "get_game_state" } },
            { "2.3.1", new[] { "roll_speed_dice" } },
            { "2.3.2", new[] { "play_card", "remove_card", "switch_clash_target", "auto_assign_cards", "clear_all_cards" } },
            { "2.3.3", new[] { "start_combat", "set_quick_mode" } },
            { "2.3", new[] { "get_combat_log", "get_game_state" } },
            { "2.3.10", new[] { "get_guest", "get_librarian" } },
            { "2.4", new[] { "get_game_state" } },
            { "2.4.4", new[] { "choose_emotion_card", "choose_emotion_target" } },
            { "2.4.5", new[] { "choose_floor_ego" } },
            { "2.5", new[] { "advance", "close_battle_result", "start_reception" } },
            { "2.6", new[] { "get_combat_page", "play_card" } },
            { "3.1", new[] { "get_inventory", "burn_books", "close_burn_result" } },
            { "3.2.1", new[] { "get_library", "select_librarian" } },
            { "3.2.2", new[] { "get_librarian", "select_librarian" } },
            { "3.2.3", new[] { "get_key_page", "equip_key_page", "unequip_key_page", "set_key_page_filters" } },
            { "3.2.4", new[] { "add_to_deck", "remove_from_deck", "clear_deck", "set_page_filters", "save_deck", "load_saved_deck" } },
            { "3.2.5", new[] { "get_battle_symbols", "equip_battle_symbol", "unequip_battle_symbol", "show_battle_symbol" } },
            { "3.2.6", new[] { "open_customization", "get_customization", "set_customization", "close_customization" } },
            { "3.2.7", new[] { "open_passive_attribution", "get_passive_attribution", "attribution_toggle_book", "attribution_toggle_passive", "set_attribution_filters", "attribution_close" } },
            { "3.2.8", new[] { "open_passive_attribution", "get_passive_attribution", "attribution_remove_passive", "release_key_page_passives", "attribution_close" } },
            { "3.3", new[] { "get_library", "get_credenza", "start_rematch" } },
            { "3.4", new[] { "get_credenza", "set_credenza_tab", "play_credenza_story", "read_book_story" } },
        };

        private static List<object> ToolsFor(string topic)
        {
            string section = topic.Substring(0, topic.LastIndexOf('.'));
            string[] tools = TopicTools.TryGetValue(topic, out string[] page) ? page
                : TopicTools.TryGetValue(section, out string[] all) ? all : new string[0];
            return new List<object>(tools);
        }

        private static bool Shown(Component button, UIManualPopup root, HashSet<GameObject> collapsible)
        {
            // Hidden by SetButtonsByCondition (inactive itself or in a hidden wrapper), but not merely inside a
            // section that isn't expanded.
            for (Transform t = button.transform; t != null && t != root.transform; t = t.parent)
            {
                if (!t.gameObject.activeSelf && !collapsible.Contains(t.gameObject))
                {
                    return false;
                }
            }
            return true;
        }

        private static string Title(UIManualButtonSlot b)
        {
            return b.txt_Title != null ? TextOf(b.txt_Title) : "";
        }

        /// <summary>A text as the game fills it: the manual's texts are keys that UITextDataLoader looks up when shown.</summary>
        private static string TextOf(TMP_Text t)
        {
            UITextDataLoader loader = t.GetComponent<UITextDataLoader>();
            string s = loader != null && !string.IsNullOrEmpty(loader.key) ? TextDataModel.GetText(loader.key, Array.Empty<object>()) : t.text;
            return StateReader.Clean(s);
        }

        private static string PageText(GameObject page)
        {
            var sb = new StringBuilder();
            string last = null;
            foreach (TMP_Text t in page.GetComponentsInChildren<TMP_Text>(true))
            {
                string s = TextOf(t);
                if (string.IsNullOrEmpty(s) || s == last)
                {
                    continue;
                }
                if (sb.Length > 0)
                {
                    sb.Append('\n');
                }
                sb.Append(s);
                last = s;
            }
            return sb.ToString();
        }
    }
}

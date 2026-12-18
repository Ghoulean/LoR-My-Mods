using System;
using System.Collections.Generic;
using HarmonyLib;
using RuinaMCP.Mcp;
using TMPro;
using UI;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The Credenza (UIStoryArchivesPanel): its tabs, the Patron Librarians' Stories, the Main Story and the
    /// Abnormality Rematches. The tools read the tab's own slots, so they list exactly what the tab shows, and act
    /// through the same handlers as clicking the slots.
    /// </summary>
    internal static class Credenza
    {
        // UIStoryArchivesPanel's tabs, in the order of its CustomTabs (TabControllerUpdated).
        private static readonly string[] TabNames = { "patron_stories", "main_story", "books", "rematches" };

        private static readonly AccessTools.FieldRef<UIStoryArchivesPanel, UICustomTabsController> Tabs =
            AccessTools.FieldRefAccess<UIStoryArchivesPanel, UICustomTabsController>("tabcontroller");

        private static readonly AccessTools.FieldRef<UISephirahStoryPanel, List<UIReviewStorySephirahSlot>> PatronFloors =
            AccessTools.FieldRefAccess<UISephirahStoryPanel, List<UIReviewStorySephirahSlot>>("slotlist");

        private static readonly AccessTools.FieldRef<UISephirahStoryPanel, List<UISmallTalkSlot>> SmallStories =
            AccessTools.FieldRefAccess<UISephirahStoryPanel, List<UISmallTalkSlot>>("talkSlotList");

        private static readonly AccessTools.FieldRef<UISmallTalkSlot, string> SmallStoryName =
            AccessTools.FieldRefAccess<UISmallTalkSlot, string>("storyname");

        private static readonly AccessTools.FieldRef<UIReviewStorySephirahSlot, List<UIReviewStoryEpSlot>> Episodes =
            AccessTools.FieldRefAccess<UIReviewStorySephirahSlot, List<UIReviewStoryEpSlot>>("Storyslot");

        private static readonly AccessTools.FieldRef<UIReviewStoryEpSlot, int> EpisodeIndex =
            AccessTools.FieldRefAccess<UIReviewStoryEpSlot, int>("episodeIdx");

        private static readonly AccessTools.FieldRef<UIReviewStoryEpSlot, TextMeshProUGUI> EpisodeName =
            AccessTools.FieldRefAccess<UIReviewStoryEpSlot, TextMeshProUGUI>("txt_name");

        private static readonly AccessTools.FieldRef<UIReviewStoryEpSlot, TextMeshProUGUI> EpisodeNumber =
            AccessTools.FieldRefAccess<UIReviewStoryEpSlot, TextMeshProUGUI>("txt_number");

        /// <summary>
        /// An episode as its slot reads ("Episode" and a numeral). Only episodes already unlocked get a slot
        /// (UIReviewStorySephirahSlot.SetData); the slot's colors are the floor's own, not a locked state.
        /// </summary>
        private static string EpisodeLabel(UIReviewStoryEpSlot ep)
        {
            TextMeshProUGUI name = EpisodeName(ep);
            TextMeshProUGUI number = EpisodeNumber(ep);
            return StateReader.Clean((name != null ? name.text : "") + " " + (number != null ? number.text : ""));
        }

        private static readonly AccessTools.FieldRef<UIStoryProgressPanel, List<UIStoryProgressIconSlot>> TimelineIcons =
            AccessTools.FieldRefAccess<UIStoryProgressPanel, List<UIStoryProgressIconSlot>>("iconList");

        private static readonly AccessTools.FieldRef<UICreatureRebattlePanel, List<UICreatureRebattleSephirahSlot>> RematchFloors =
            AccessTools.FieldRefAccess<UICreatureRebattlePanel, List<UICreatureRebattleSephirahSlot>>("slotlist");

        private static readonly AccessTools.FieldRef<UICreatureRebattleSephirahSlot, List<UICreatureRebattleNumberSlot>> RematchLevels =
            AccessTools.FieldRefAccess<UICreatureRebattleSephirahSlot, List<UICreatureRebattleNumberSlot>>("numList");

        private static readonly AccessTools.FieldRef<UICreatureRebattleSephirahSlot, List<UICreatureRebattleNumberSlot>> KeterFinalLevels =
            AccessTools.FieldRefAccess<UICreatureRebattleSephirahSlot, List<UICreatureRebattleNumberSlot>>("keterfinalNumList");

        private static readonly AccessTools.FieldRef<UICreatureRebattleSephirahSlot, SephirahType> RematchFloor =
            AccessTools.FieldRefAccess<UICreatureRebattleSephirahSlot, SephirahType>("sephirah");

        private static readonly AccessTools.FieldRef<UICreatureRebattleNumberSlot, GameObject> LevelShown =
            AccessTools.FieldRefAccess<UICreatureRebattleNumberSlot, GameObject>("rect_data");

        private static readonly AccessTools.FieldRef<UICreatureRebattleNumberSlot, TextMeshProUGUI> LevelName =
            AccessTools.FieldRefAccess<UICreatureRebattleNumberSlot, TextMeshProUGUI>("text_name");

        private static readonly AccessTools.FieldRef<UICreatureRebattleNumberSlot, TextMeshProUGUI> LevelNumber =
            AccessTools.FieldRefAccess<UICreatureRebattleNumberSlot, TextMeshProUGUI>("txt_number");

        private static readonly AccessTools.FieldRef<UICreatureRebattleNumberSlot, bool> LevelIsFinal =
            AccessTools.FieldRefAccess<UICreatureRebattleNumberSlot, bool>("isFinalBattle");

        /// <summary>The Credenza, if it's the open screen.</summary>
        public static UIStoryArchivesPanel OpenPanel()
        {
            UI.UIController ui = UI.UIController.Instance;
            if (GameAccess.SceneName() != "library" || ui == null || ui.CurrentUIPhase != UIPhase.Story)
            {
                return null;
            }
            UIStoryArchivesPanel panel = ui.GetUIPanel(UIPanelType.Story) as UIStoryArchivesPanel;
            return panel != null && panel.isActiveAndEnabled ? panel : null;
        }

        private static UIStoryArchivesPanel RequirePanel()
        {
            return OpenPanel() ?? throw new ToolException("This tool only works while the Credenza is open.");
        }

        private static UIStoryArchivesPanel RequireActionable()
        {
            UIStoryArchivesPanel panel = RequirePanel();
            if (Flow.PopupOpen())
            {
                throw new ToolException("A popup is open; answer it first.");
            }
            return panel;
        }

        private static string CurrentTab(UIStoryArchivesPanel panel)
        {
            int index = Tabs(panel).GetCurrentIndex();
            return index >= 0 && index < TabNames.Length ? TabNames[index] : index.ToString();
        }

        /// <summary>The tabs the Credenza shows (Books and Rematches appear only once they have entries).</summary>
        private static List<object> ShownTabs(UIStoryArchivesPanel panel)
        {
            UICustomTabsController tabs = Tabs(panel);
            var shown = new List<object>();
            for (int i = 0; i < tabs.CustomTabs.Length && i < TabNames.Length; i++)
            {
                if (tabs.CustomTabs[i] != null && tabs.CustomTabs[i].gameObject.activeSelf)
                {
                    TextMeshProUGUI label = tabs.CustomTabs[i].GetComponentInChildren<TextMeshProUGUI>(true);
                    shown.Add(new JsonObject { { "tab", TabNames[i] }, { "label", label != null ? StateReader.Clean(label.text) : null } });
                }
            }
            return shown;
        }

        public static JsonObject Read()
        {
            UIStoryArchivesPanel panel = RequirePanel();
            string tab = CurrentTab(panel);
            var result = new JsonObject { { "tab", tab }, { "tabs", ShownTabs(panel) } };
            switch (tab)
            {
                case "patron_stories":
                    result["floors"] = PatronEpisodes(panel);
                    result["small_stories"] = SmallStoryList(panel);
                    break;
                case "main_story":
                    result["stories"] = MainStories(panel);
                    result["chapter_stories"] = ChapterStories.List(panel.battleStoryPanel.progressPanel);
                    break;
                case "rematches":
                    result["floors"] = Rematches(panel);
                    break;
                case "books":
                    result["chapters"] = BookChapters(panel);
                    break;
                default:
                    break;
            }
            return result;
        }

        public static JsonObject SetTab(string tab)
        {
            UIStoryArchivesPanel panel = RequireActionable();
            int index = Array.IndexOf(TabNames, tab);
            UICustomTabsController tabs = Tabs(panel);
            if (index < 0 || index >= tabs.CustomTabs.Length || !tabs.CustomTabs[index].gameObject.activeSelf)
            {
                throw new ToolException("The Credenza doesn't show a '" + tab + "' tab. See get_credenza for its tabs.");
            }
            // The game's own tab switch (UIStoryArchivesPanel.OnRTEvent): the tab button's click, then
            // TabControllerUpdated, which shows that tab's panel. The tab change event alone didn't on the first
            // open after a restart, leaving the patron grid under the Books tab. Updating even when the tab is
            // already current redraws a stale panel.
            tabs.CustomTabs[index].OnMouseClicked();
            panel.TabControllerUpdated();
            return Read();
        }

        private static List<object> PatronEpisodes(UIStoryArchivesPanel panel)
        {
            var floors = new List<object>();
            foreach (UIReviewStorySephirahSlot floor in PatronFloors(panel.sephirahStoryPanel))
            {
                if (floor == null || !floor.isOpen || !floor.gameObject.activeSelf)
                {
                    continue;
                }
                var episodes = new List<object>();
                foreach (UIReviewStoryEpSlot ep in Episodes(floor))
                {
                    if (ep != null && ep.isOpen && ep.gameObject.activeSelf)
                    {
                        episodes.Add(new JsonObject { { "episode", EpisodeIndex(ep) }, { "name", EpisodeLabel(ep) } });
                    }
                }
                floors.Add(new JsonObject { { "floor", floor.sephirah.ToString() }, { "episodes", episodes } });
            }
            return floors;
        }

        private static List<object> SmallStoryList(UIStoryArchivesPanel panel)
        {
            var list = new List<object>();
            List<UISmallTalkSlot> slots = SmallStories(panel.sephirahStoryPanel);
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i] != null && slots[i].gameObject.activeSelf)
                {
                    TextMeshProUGUI label = slots[i].GetComponentInChildren<TextMeshProUGUI>(true);
                    list.Add(new JsonObject { { "number", i + 1 }, { "label", label != null ? StateReader.Clean(label.text) : null } });
                }
            }
            return list;
        }

        /// <summary>The Main Story tab's timeline: each reception it shows, with the stories before and after it.</summary>
        private static List<object> MainStories(UIStoryArchivesPanel panel)
        {
            var list = new List<object>();
            foreach ((UIStoryProgressIconSlot icon, int index, StageClassInfo stage) in TimelineStages(panel))
            {
                var entry = new JsonObject
                {
                    { "stage_id", GameAccess.IdText(stage.id) },
                    { "name", StateReader.Clean(Singleton<StageNameXmlList>.Instance.GetName(stage)) },
                    { "chapter", stage.chapter },
                    { "has_start_story", StoryPlayable(stage.GetStartStory()) },
                    { "has_end_story", StoryPlayable(stage.GetEndStory()) },
                };
                Library.AddTimelineRow(entry, icon, stage);
                list.Add(entry);
            }
            return list;
        }

        private static IEnumerable<(UIStoryProgressIconSlot, int, StageClassInfo)> TimelineStages(UIStoryArchivesPanel panel)
        {
            List<UIStoryProgressIconSlot> icons = TimelineIcons(panel.battleStoryPanel.progressPanel);
            if (icons == null)
            {
                yield break;
            }
            foreach (UIStoryProgressIconSlot icon in icons)
            {
                if (icon == null || !icon.gameObject.activeInHierarchy || icon._storyData == null)
                {
                    continue;
                }
                for (int i = 0; i < icon._storyData.Count && i < icon.IconLevels.Length; i++)
                {
                    StageClassInfo stage = icon._storyData[i];
                    if (stage != null && icon.IconLevels[i].root != null && icon.IconLevels[i].root.activeSelf)
                    {
                        yield return (icon, i, stage);
                    }
                }
            }
        }

        private static List<object> Rematches(UIStoryArchivesPanel panel)
        {
            var floors = new List<object>();
            foreach (UICreatureRebattleSephirahSlot floor in RematchFloors(panel.creatureRebattlePanel))
            {
                if (floor == null || !floor.gameObject.activeSelf)
                {
                    continue;
                }
                var entry = new JsonObject { { "floor", RematchFloor(floor).ToString() }, { "levels", LevelList(RematchLevels(floor)) } };
                if (RematchFloor(floor) == SephirahType.Keter)
                {
                    // Shown after the floor's Final toggle (UICreatureRebattleSephirahSlot.OnClicketerFinal).
                    entry["keter_final"] = LevelList(KeterFinalLevels(floor));
                }
                floors.Add(entry);
            }
            return floors;
        }

        private static List<object> LevelList(List<UICreatureRebattleNumberSlot> slots)
        {
            var list = new List<object>();
            if (slots == null)
            {
                return list;
            }
            for (int i = 0; i < slots.Count; i++)
            {
                UICreatureRebattleNumberSlot slot = slots[i];
                if (slot == null || LevelShown(slot) == null || !LevelShown(slot).activeSelf)
                {
                    continue;
                }
                var j = new JsonObject
                {
                    { "level", i + 1 },
                    { "label", StateReader.Clean(LevelNumber(slot).text) },
                    { "name", StateReader.Clean(LevelName(slot).text) },
                };
                if (LevelIsFinal(slot))
                {
                    j["final"] = true;
                }
                list.Add(j);
            }
            return list;
        }

        private static readonly AccessTools.FieldRef<UIBookStoryPanel, List<UIBookStoryChapterSlot>> BookChapterSlots =
            AccessTools.FieldRefAccess<UIBookStoryPanel, List<UIBookStoryChapterSlot>>("bookStoryChapterSlots");

        private static readonly AccessTools.FieldRef<UIBookStoryChapterSlot, List<UIBookStoryEpisodeSlot>> BookEpisodeSlots =
            AccessTools.FieldRefAccess<UIBookStoryChapterSlot, List<UIBookStoryEpisodeSlot>>("EpisodeSlots");

        private static readonly AccessTools.FieldRef<UIBookStoryEpisodeSlot, TextMeshProUGUI> BookEpisodeName =
            AccessTools.FieldRefAccess<UIBookStoryEpisodeSlot, TextMeshProUGUI>("episodeText");

        /// <summary>
        /// The Books tab: chapters, each with its episodes (and an "Others" group), each with the key pages whose
        /// stories it holds (UIBookStoryChapterSlot.SetEpisodeSlots).
        /// </summary>
        private static List<object> BookChapters(UIStoryArchivesPanel panel)
        {
            var chapters = new List<object>();
            foreach ((UIBookStoryChapterSlot chapter, List<UIBookStoryEpisodeSlot> episodes) in BookTree(panel))
            {
                var eps = new List<object>();
                foreach (UIBookStoryEpisodeSlot ep in episodes)
                {
                    var books = new List<object>();
                    foreach (BookXmlInfo b in ep.books)
                    {
                        books.Add(new JsonObject { { "book_id", GameAccess.IdText(b.id) }, { "name", StateReader.Clean(b.Name) } });
                    }
                    eps.Add(new JsonObject { { "name", StateReader.Clean(BookEpisodeName(ep)?.text) }, { "key_pages", books } });
                }
                chapters.Add(new JsonObject
                {
                    { "chapter", chapter.chapter },
                    { "name", StateReader.Clean(TextDataModel.GetText("ui_maintitle_citystate_" + chapter.chapter, Array.Empty<object>())) },
                    { "episodes", eps },
                });
            }
            return chapters;
        }

        private static List<(UIBookStoryChapterSlot, List<UIBookStoryEpisodeSlot>)> BookTree(UIStoryArchivesPanel panel)
        {
            var tree = new List<(UIBookStoryChapterSlot, List<UIBookStoryEpisodeSlot>)>();
            foreach (UIBookStoryChapterSlot chapter in BookChapterSlots(panel.bookStoryPanel) ?? new List<UIBookStoryChapterSlot>())
            {
                if (chapter == null || !chapter.gameObject.activeSelf)
                {
                    continue;
                }
                // Unused episode slots are deactivated; the list itself is hidden until the chapter is opened.
                List<UIBookStoryEpisodeSlot> used = (BookEpisodeSlots(chapter) ?? new List<UIBookStoryEpisodeSlot>())
                    .FindAll(e => e != null && e.gameObject.activeSelf && e.books != null && e.books.Count > 0);
                tree.Add((chapter, used));
            }
            return tree;
        }

        /// <summary>The story text the Books tab shows for a key page (UIBookStoryPanel.ShowEquipPageStory).</summary>
        public static JsonObject BookStory(string bookId)
        {
            UIStoryArchivesPanel panel = RequirePanel();
            RequireTab(panel, "books");
            foreach ((UIBookStoryChapterSlot _, List<UIBookStoryEpisodeSlot> episodes) in BookTree(panel))
            {
                foreach (UIBookStoryEpisodeSlot ep in episodes)
                {
                    BookXmlInfo book = ep.books.Find(b => GameAccess.IdText(b.id) == bookId);
                    if (book == null)
                    {
                        continue;
                    }
                    BookXmlInfo data = Singleton<BookXmlList>.Instance.GetData(book.id, true);
                    var paragraphs = new List<object>();
                    foreach (string p in data?.Desc ?? new List<string>())
                    {
                        paragraphs.Add(StateReader.Clean(p));
                    }
                    return new JsonObject { { "book_id", bookId }, { "name", StateReader.Clean(book.Name) }, { "story", paragraphs } };
                }
            }
            throw new ToolException("The Books tab lists no key page " + bookId + ". See get_credenza.");
        }

        private static void RequireTab(UIStoryArchivesPanel panel, string tab)
        {
            if (CurrentTab(panel) != tab)
            {
                throw new ToolException("Switch the Credenza to its '" + tab + "' tab first (set_credenza_tab).");
            }
        }

        /// <summary>A rematch level's slot: asks for confirmation in the game's popup, as clicking it does.</summary>
        public static JsonObject StartRematch(string floorName, int level, bool keterFinal)
        {
            UIStoryArchivesPanel panel = RequireActionable();
            RequireTab(panel, "rematches");
            foreach (UICreatureRebattleSephirahSlot floor in RematchFloors(panel.creatureRebattlePanel))
            {
                if (floor == null || !floor.gameObject.activeSelf || !string.Equals(RematchFloor(floor).ToString(), floorName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                List<UICreatureRebattleNumberSlot> slots = keterFinal ? KeterFinalLevels(floor) : RematchLevels(floor);
                if (slots == null || level < 1 || level > slots.Count || LevelShown(slots[level - 1]) == null || !LevelShown(slots[level - 1]).activeSelf)
                {
                    throw new ToolException("The " + floorName + " row shows no " + (keterFinal ? "keter_final " : "") + "level " + level + ". See get_credenza.");
                }
                UICreatureRebattleNumberSlot slot = slots[level - 1];
                slot.OnPointerClick();
                return new JsonObject
                {
                    { "rematch", StateReader.Clean(LevelName(slot).text) },
                    { "next", "The game asks for confirmation in a popup (see 'popup'; answer_popup yes starts the battle)." },
                };
            }
            throw new ToolException("The rematch tab shows no " + floorName + " row. See get_credenza.");
        }

        /// <summary>A patron episode's slot (UIReviewStorySephirahSlot.OnClickStory): plays that story.</summary>
        public static JsonObject PlayPatronStory(string floorName, int episode)
        {
            UIStoryArchivesPanel panel = RequireActionable();
            RequireTab(panel, "patron_stories");
            foreach (UIReviewStorySephirahSlot floor in PatronFloors(panel.sephirahStoryPanel))
            {
                if (floor == null || !floor.isOpen || !string.Equals(floor.sephirah.ToString(), floorName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                UIReviewStoryEpSlot ep = Episodes(floor).Find(e => e != null && e.isOpen && e.gameObject.activeSelf && EpisodeIndex(e) == episode)
                    ?? throw new ToolException("The " + floorName + " row shows no episode " + episode + ". See get_credenza.");
                UISoundManager.instance.PlayEffectSound(UISoundType.Ui_BookApply);
                floor.OnClickStory(EpisodeIndex(ep));
                return new JsonObject { { "ok", true }, { "playing", floor.sephirah + " " + EpisodeLabel(ep) } };
            }
            throw new ToolException("The Patron Librarians' Stories tab shows no " + floorName + " row. See get_credenza.");
        }

        /// <summary>A Small Story slot (UISmallTalkSlot.OnPointerClick): plays that story.</summary>
        public static JsonObject PlaySmallStory(int number)
        {
            UIStoryArchivesPanel panel = RequireActionable();
            RequireTab(panel, "patron_stories");
            List<UISmallTalkSlot> slots = SmallStories(panel.sephirahStoryPanel);
            if (number < 1 || number > slots.Count || slots[number - 1] == null || !slots[number - 1].gameObject.activeSelf)
            {
                throw new ToolException("The tab shows no small story " + number + ". See get_credenza.");
            }
            string story = SmallStoryName(slots[number - 1]);
            UISoundManager.instance.PlayEffectSound(UISoundType.Ui_Click);
            UI.UIController.Instance.OpenStory(story, delegate
            {
                GameSceneManager.Instance.ActivateUIController(false);
                UI.UIController.Instance.CallUIPhase(UIPhase.Story);
            }, false);
            return new JsonObject { { "ok", true } };
        }

        /// <summary>
        /// A reception's story that the game can play. GetStartStory/GetEndStory only check the stage's own entry
        /// (StageStoryInfo.valid); a few name a story that doesn't exist (Index Proselytes' post-battle 5_6_2: The
        /// Index's group in Chapter 5 has one episode), and the game's button then does nothing. Vanilla stories are
        /// looked up in StorySerializer.chapters; mod stories and chapters not loaded are taken on trust.
        /// </summary>
        private static bool StoryPlayable(StageStoryInfo story)
        {
            if (story == null)
            {
                return false;
            }
            if (story.IsMod || StorySerializer.chapters == null)
            {
                return true;
            }
            string[] parts = (story.story ?? "").Split('_');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int chapter) || !int.TryParse(parts[1], out int group)
                || !int.TryParse(parts[2], out int episode))
            {
                chapter = story.chapter;
                group = story.group;
                episode = story.episode;
            }
            if (!StorySerializer.chapters.TryGetValue(chapter, out WorkParser.ScenarioRoot root) || root?.groups == null)
            {
                return true;
            }
            return group >= 1 && group <= root.groups.Count && root.groups[group - 1].episodes != null
                && episode >= 1 && episode <= root.groups[group - 1].episodes.Count;
        }

        /// <summary>The Main Story tab: a chapter icon's part (ChapterStories.Play).</summary>
        public static JsonObject PlayChapterStory(int chapter, int part)
        {
            UIStoryArchivesPanel panel = RequireActionable();
            RequireTab(panel, "main_story");
            return new JsonObject { { "ok", true }, { "playing", ChapterStories.Play(panel.battleStoryPanel.progressPanel, chapter, part) } };
        }

        /// <summary>
        /// The Main Story tab: selects the reception on the timeline (UIBattleStoryPanel.SelectedStory) and presses
        /// its story button before or after it (UIBattleStoryInfoPanel.OnClickStoryButton).
        /// </summary>
        public static JsonObject PlayMainStory(string stageId, bool end)
        {
            UIStoryArchivesPanel panel = RequireActionable();
            RequireTab(panel, "main_story");
            foreach ((UIStoryProgressIconSlot icon, int index, StageClassInfo stage) in TimelineStages(panel))
            {
                if (GameAccess.IdText(stage.id) != stageId)
                {
                    continue;
                }
                StageStoryInfo story = end ? stage.GetEndStory() : stage.GetStartStory();
                if (story == null)
                {
                    throw new ToolException("This reception has no story " + (end ? "after" : "before") + " it (the game disables that button).");
                }
                if (!StoryPlayable(story))
                {
                    throw new ToolException("This reception has no " + (end ? "post-battle" : "pre-battle") + " story to play: its stage names story "
                        + story.story + ", which the game's story data doesn't contain, so the button does nothing. Nothing happened.");
                }
                panel.battleStoryPanel.SelectedStory(icon, index);
                panel.battleStoryPanel.storyInfoPanel.OnClickStoryButton(end ? 1 : 0);
                return new JsonObject { { "ok", true }, { "playing", StateReader.Clean(Singleton<StageNameXmlList>.Instance.GetName(stage)) + (end ? " (after)" : " (before)") } };
            }
            throw new ToolException("The Main Story tab shows no reception " + stageId + ". See get_credenza.");
        }
    }
}

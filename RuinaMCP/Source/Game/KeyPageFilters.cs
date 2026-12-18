using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using RuinaMCP.Mcp;
using UI;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The key page screen's list views, set through the screen's own controls: the left list's My Favorites /
    /// Equipped Page buttons (OnClickBookMark / OnClickEquipedBook), the centre list's Full View / Enhanced Pages /
    /// Attributed Key Pages tabs (UIBookListSortPanel's tabs) and its chapter toggles (UIStoryGradeFilter). The
    /// librarian screen (UIEquipPageInventoryPanel) and the reception setup (UISettingEquipPageInvenPanel) have
    /// parallel classes with the same field names, so both are read through Traverse.
    /// </summary>
    internal static class KeyPageFilters
    {
        private static readonly string[] Views = { "all", "enhanced", "attributed" };
        private static readonly string[] LeftViews = { "favorites", "equipped" };

        private sealed class KeyPageScreen
        {
            public Component Left;
            public Component List;
        }

        private static KeyPageScreen Find()
        {
            // The library's key page panel can stay active behind the reception setup, so the UI phase decides.
            if (UI.UIController.Instance != null && UI.UIController.Instance.CurrentUIPhase == UIPhase.BattleSetting)
            {
                foreach (UISettingEquipPageInvenPanel panel in SceneObjects.All<UISettingEquipPageInvenPanel>())
                {
                    if (panel.isActiveAndEnabled && panel.EquipPageScrollList != null)
                    {
                        return new KeyPageScreen { Left = panel.EquipLeftPanel, List = panel.EquipPageScrollList };
                    }
                }
                return null;
            }
            foreach (UIEquipPageInventoryPanel panel in SceneObjects.All<UIEquipPageInventoryPanel>())
            {
                if (panel.isActiveAndEnabled && panel.EquipPageScrollListPanel != null)
                {
                    return new KeyPageScreen { Left = panel.EquipLeftPanel, List = panel.EquipPageScrollListPanel };
                }
            }
            return null;
        }

        private static KeyPageScreen Require()
        {
            return Find() ?? throw new ToolException("No key page list is open. Open a librarian's Key Page tab (or the reception setup's key page editor) first.");
        }

        /// <summary>The centre list's pages as the screen shows them: grouped by story, in the screen's order.</summary>
        public static List<BookModel> Listed()
        {
            return Listed(Require());
        }

        private static List<BookModel> Listed(KeyPageScreen screen)
        {
            var books = new List<BookModel>();
            Traverse list = Traverse.Create(screen.List);
            IList keys = list.Field("totalkeysdata").GetValue<IList>();
            IDictionary groups = list.Field("currentStoryBooksDic").GetValue<IDictionary>();
            if (keys == null || groups == null)
            {
                return books;
            }
            foreach (object key in keys)
            {
                if (groups[key] is List<BookModel> group)
                {
                    // Each group's slot sorts its pages by rarity (UIInvenEquipPageListSlot.ApplyFilterBooksInStory).
                    var sorted = new List<BookModel>(group);
                    sorted.Sort(SortUtil.EquipPageCompByRarity);
                    books.AddRange(sorted);
                }
            }
            return books;
        }

        public static JsonObject Set(JsonObject args)
        {
            KeyPageScreen screen = Require();
            Traverse list = Traverse.Create(screen.List);
            UIBookListSortPanel sort = list.Field("bookSortFilter").GetValue<UIBookListSortPanel>();
            UIStoryGradeFilter grades = list.Field("GradeFilter").GetValue<UIStoryGradeFilter>();
            List<UIStoryGradeFilterSlot> gradeSlots = Traverse.Create(grades).Field("gradeSlots").GetValue<List<UIStoryGradeFilterSlot>>();

            // Check every argument before changing anything.
            int view = -1;
            if (args["view"] is string viewName)
            {
                view = Array.IndexOf(Views, viewName.Trim().ToLowerInvariant());
                if (view < 0)
                {
                    throw new ToolException("view is one of: " + string.Join(", ", Views) + ".");
                }
            }
            int left = -1;
            if (args["left_list"] is string leftName)
            {
                left = Array.IndexOf(LeftViews, leftName.Trim().ToLowerInvariant());
                if (left < 0)
                {
                    throw new ToolException("left_list is one of: " + string.Join(", ", LeftViews) + ".");
                }
            }
            bool setChapter = args.ContainsKey("chapter");
            UIStoryGradeFilterSlot chapterSlot = null;
            if (setChapter && Convert.ToInt32(args["chapter"]) != 0)
            {
                // 0 shows every chapter (a null argument counts as left out).
                int chapter = Convert.ToInt32(args["chapter"]);
                chapterSlot = gradeSlots.Find(s => (int)s.Grade == chapter && s.isActiveAndEnabled)
                    ?? throw new ToolException("The chapter filter has no chapter " + chapter + " (it shows the chapters reached so far).");
            }

            bool listChanged = false;
            if (view >= 0)
            {
                // The tab's own click: OnSelectTab updates the tabs and fires OnTabChanged, which redraws the list.
                Traverse.Create(sort).Field("bookListFilterTabsController").GetValue<UICustomTabsController>().OnSelectTab(view);
            }
            if (setChapter)
            {
                foreach (UIStoryGradeFilterSlot slot in gradeSlots)
                {
                    slot.SetToggleOn(slot == chapterSlot);
                }
                Traverse.Create(grades).Field("currentSlot").SetValue(chapterSlot);
                listChanged = true;
            }
            if (listChanged)
            {
                list.Method("OnChangeBookSort").GetValue();
            }
            if (left == 0)
            {
                Traverse.Create(screen.Left).Method("OnClickBookMark").GetValue();
            }
            else if (left == 1)
            {
                Traverse.Create(screen.Left).Method("OnClickEquipedBook").GetValue();
            }
            return Read(screen);
        }

        private static JsonObject Read(KeyPageScreen screen)
        {
            Traverse list = Traverse.Create(screen.List);
            UIBookListSortPanel sort = list.Field("bookSortFilter").GetValue<UIBookListSortPanel>();
            UIStoryGradeFilter grades = list.Field("GradeFilter").GetValue<UIStoryGradeFilter>();
            List<Grade> chapters = grades.GetStoryGradeFilter();
            var leftState = Traverse.Create(screen.Left).Property("CurrentShowState").GetValue<UIBookInvenLeftPanelShowState>();
            Traverse leftList = Traverse.Create(screen.Left).Property("EquipPageList");
            List<BookModel> leftBooks = leftList.Field("applyfilterBookModelList").GetValue<List<BookModel>>() ?? new List<BookModel>();
            var leftItems = new List<object>();
            foreach (BookModel b in leftBooks)
            {
                leftItems.Add(new JsonObject { { "instance_id", Library.KeyPageId(b) }, { "name", StateReader.Clean(b.GetName()) } });
            }
            return new JsonObject
            {
                { "view", Views[Math.Max(0, Math.Min(Views.Length - 1, (int)sort.CheckBookListFilter()))] },
                { "chapter", chapters.Count > 0 ? (object)(int)chapters[0] : null },
                { "listed", Listed(screen).Count },
                { "left_list", leftState == UIBookInvenLeftPanelShowState.BookMark ? LeftViews[0] : LeftViews[1] },
                { "left_pages", leftItems },
                { "next", "get_inventory kind=key_pages listed_only=true lists the centre list's pages, in its order." },
            };
        }
    }
}

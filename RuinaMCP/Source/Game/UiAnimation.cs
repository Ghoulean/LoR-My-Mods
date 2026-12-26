using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using RuinaMCP.Mcp;
using UI;
using UnityEngine;
using UnityEngine.UI;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Tools that stand for a player's clicks let the screen show the way there: a list scrolls to the item, the
    /// click lands, and the screen gets a moment to show each step. Timings are real time (unscaled, so the game's
    /// speed-up doesn't shorten them), not frames: the game runs at whatever frame rate the machine gives it, and a
    /// pause of so many frames lasts a different time on each. Every wait also lets at least one frame render, so
    /// each step is drawn however slow the frames are. A tool's run is an iterator that yields how many
    /// milliseconds to wait before it goes on (0: just the next frame); Steps turns it into a MainThread.Poll
    /// step, so the tool returns once it has all played and the agent never sees any of it. Main thread only.
    /// </summary>
    internal static class UiAnimation
    {
        // ---- timings, in milliseconds of real time ----

        /// <summary>A list's scroll from where it is to where the item shows.</summary>
        public const int ScrollMs = 250;

        /// <summary>The pause between the steps of a click sequence, so each shows before the next.</summary>
        public const int PauseMs = 150;

        /// <summary>Each letter typed in a search bar.</summary>
        public const int KeystrokeMs = 40;

        /// <summary>After each + on the book-burning screen, so the burn list visibly fills up.</summary>
        public const int BurnPerBookMs = 150;

        /// <summary>After play_card places a page, so a page placed and combat started at once still shows first.</summary>
        public const int PlayCardMs = 150;

        /// <summary>
        /// Before an abnormality or floor E.G.O page is picked, so its panel is fully up first: the game fades it in
        /// over 0.25 s (LevelUpUI.ShowRoutine) but takes a pick from its first frame.
        /// </summary>
        public const int ChoiceShowMs = 300;

        /// <summary>
        /// From picking an abnormality page to picking the librarian who gets it, so both steps show: the game opens
        /// the librarian selectors 0.1 s after the pick, but fades the page panel out over 0.5 s more.
        /// </summary>
        public const int EmotionTargetMs = 600;

        /// <summary>The clock the timings use: real seconds since start-up, unaffected by Time.timeScale.</summary>
        public static float Now
        {
            get
            {
                return Time.realtimeSinceStartup;
            }
        }

        /// <summary>
        /// A run as steps for MainThread.Poll. The run yields milliseconds to wait and reports its result through
        /// the callback it was given; an exception it throws fails the tool, as a direct tool call would.
        /// </summary>
        public static Func<Step<JsonObject>> Steps(Func<Action<JsonObject>, IEnumerator<int>> start)
        {
            IEnumerator<int> run = null;
            JsonObject result = null;
            float waitUntil = -1f;
            return () =>
            {
                if (run == null)
                {
                    run = start(r => result = r);
                }
                else if (Now < waitUntil)
                {
                    return Step<JsonObject>.Wait;
                }
                // Any yield returns to the next frame at the earliest, so at least one frame renders per wait.
                if (run.MoveNext())
                {
                    waitUntil = Now + run.Current / 1000f;
                    return Step<JsonObject>.Wait;
                }
                return new Step<JsonObject>(result);
            };
        }

        /// <summary>Ease in and out over 0..1, so a scroll starts and stops gently.</summary>
        public static float Ease(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }

    /// <summary>
    /// A grid list that pages by rows behind a UICustomScrollBar: the deck editor's combat pages
    /// (UIInvenCardListScroll) and the Passive Attribution window's key pages (UIPassiveSuccessionBookListPanel).
    /// Both keep the same private fields: curRow (the top row shown), row (rows drawn; row - 1 show in full),
    /// column, slotHeight and scrollBar, and turn the scroll rect's content y into curRow in OnChangeScrollValue.
    /// </summary>
    internal static class GridScroll
    {
        private static Traverse Of(Component list)
        {
            return Traverse.Create(list);
        }

        private static int CurRow(Component list)
        {
            return Of(list).Field("curRow").GetValue<int>();
        }

        private static int Rows(Component list)
        {
            return Of(list).Field("row").GetValue<int>();
        }

        private static int Columns(Component list)
        {
            return Of(list).Field("column").GetValue<int>();
        }

        private static float SlotHeight(Component list)
        {
            return Of(list).Field("slotHeight").GetValue<float>();
        }

        private static UICustomScrollBar Bar(Component list)
        {
            return Of(list).Field("scrollBar").GetValue<UICustomScrollBar>();
        }

        /// <summary>Whether the item at index is in the rows the list shows in full.</summary>
        public static bool OnScreen(Component list, int index)
        {
            if (index < 0)
            {
                return false;
            }
            int first = CurRow(list) * Columns(list);
            return index >= first && index < first + (Rows(list) - 1) * Columns(list);
        }

        /// <summary>The top row that shows the item at index with the least scrolling, given count items listed.</summary>
        public static int TargetRow(Component list, int index, int count)
        {
            int itemRow = index / Columns(list);
            int top = CurRow(list);
            int target = itemRow < top ? itemRow : itemRow - (Rows(list) - 2);
            int maxRow = Mathf.Max(0, (count - 1) / Columns(list) - (Rows(list) - 2));
            return Mathf.Clamp(target, 0, maxRow);
        }

        /// <summary>
        /// Scrolls so the item at index shows, over UiAnimation.ScrollMs, as dragging the bar does;
        /// yields nothing when it already shows. 'scrolled' reports which.
        /// </summary>
        public static IEnumerator<int> ScrollIntoView(Component list, int index, int count, Action<bool> scrolled)
        {
            if (index < 0 || OnScreen(list, index))
            {
                scrolled(false);
                yield break;
            }
            scrolled(true);
            UICustomScrollBar bar = Bar(list);
            float from = bar.Top;
            float to = TargetRow(list, index, count) * SlotHeight(list);
            float start = UiAnimation.Now;
            float t;
            do
            {
                if (list == null)
                {
                    yield break;
                }
                t = (UiAnimation.Now - start) * 1000f / UiAnimation.ScrollMs;
                bar.scrollRect.StopMovement();
                bar.SetScrollVector(new Vector2(0f, Mathf.Lerp(from, to, UiAnimation.Ease(t))));
                Of(list).Method("OnChangeScrollValue").GetValue();
                yield return 0;
            }
            while (t < 1f);
        }
    }

    /// <summary>
    /// The key page screen's centre list (UIEquipPageScrollList, or UISettingEquipPageScrollList in reception setup,
    /// with the same fields): story groups of key pages, each a title and rows of slotCountByLine pages. Only
    /// viewListcount groups exist at a time; the list recycles them as it scrolls (SwapUp/SwapDown), so a
    /// position is the height of the groups above the first one built (currentslotcount) plus the content's y.
    /// Dragging the scroll bar (OnChangeValueScrollBar) turns its value, a fraction of scrolltotalheight, into
    /// such a position, so the tools scroll by setting the value as a drag does.
    /// </summary>
    internal static class KeyPageListView
    {
        private sealed class Geometry
        {
            public float Top;
            public float Bottom;
        }

        /// <summary>The open key page list (library key page screen or reception setup), or null.</summary>
        public static Component FindList()
        {
            if (UI.UIController.Instance != null && UI.UIController.Instance.CurrentUIPhase == UIPhase.BattleSetting)
            {
                foreach (UISettingEquipPageInvenPanel panel in SceneObjects.All<UISettingEquipPageInvenPanel>())
                {
                    if (panel.isActiveAndEnabled && panel.EquipPageScrollList != null)
                    {
                        return panel.EquipPageScrollList;
                    }
                }
                return null;
            }
            foreach (UIEquipPageInventoryPanel panel in SceneObjects.All<UIEquipPageInventoryPanel>())
            {
                if (panel.isActiveAndEnabled && panel.EquipPageScrollListPanel != null)
                {
                    return panel.EquipPageScrollListPanel;
                }
            }
            return null;
        }

        /// <summary>The panel whose OnClickSlot opens a key page's buttons (and its preview), as clicking it does.</summary>
        private static Component FindPanel()
        {
            if (UI.UIController.Instance != null && UI.UIController.Instance.CurrentUIPhase == UIPhase.BattleSetting)
            {
                foreach (UISettingEquipPageInvenPanel panel in SceneObjects.All<UISettingEquipPageInvenPanel>())
                {
                    if (panel.isActiveAndEnabled)
                    {
                        return panel;
                    }
                }
                return null;
            }
            foreach (UIEquipPageInventoryPanel panel in SceneObjects.All<UIEquipPageInventoryPanel>())
            {
                if (panel.isActiveAndEnabled)
                {
                    return panel;
                }
            }
            return null;
        }

        /// <summary>The slot drawing the book now, or null if its group isn't built.</summary>
        public static UIOriginEquipPageSlot SlotOf(Component list, BookModel book)
        {
            List<UIOriginEquipPageSlot> slots = Traverse.Create(list).Field("allslotlist").GetValue<List<UIOriginEquipPageSlot>>();
            return slots?.Find(s => s != null && s.BookDataModel == book && s.gameObject.activeInHierarchy);
        }

        /// <summary>Whether the book's slot is drawn wholly inside the list's window.</summary>
        public static bool OnScreen(Component list, BookModel book)
        {
            UIOriginEquipPageSlot slot = SlotOf(list, book);
            if (slot == null)
            {
                return false;
            }
            RectTransform window = Traverse.Create(list).Field("rect").GetValue<RectTransform>();
            var w = new Vector3[4];
            var s = new Vector3[4];
            window.GetWorldCorners(w);
            ((RectTransform)slot.transform).GetWorldCorners(s);
            // Corners: 0 bottom-left, 2 top-right. A little slack for rounding.
            float slack = (w[1].y - w[0].y) * 0.01f;
            return s[0].y >= w[0].y - slack && s[1].y <= w[1].y + slack;
        }

        /// <summary>The book's row, in list pixels from the top of the first group, or null if it isn't listed.</summary>
        private static Geometry Locate(Component list, BookModel book)
        {
            Traverse t = Traverse.Create(list);
            IList keys = t.Field("totalkeysdata").GetValue<IList>();
            IDictionary groups = t.Field("currentStoryBooksDic").GetValue<IDictionary>();
            float title = t.Field("titleheight").GetValue<float>();
            float line = t.Field("slotLineHeight").GetValue<float>();
            float perLine = t.Field("slotCountByLine").GetValue<float>();
            IList heights = t.Field("heightdatalist").GetValue<IList>();
            if (keys == null || groups == null || heights == null)
            {
                return null;
            }
            float y = 0f;
            for (int g = 0; g < keys.Count && g < heights.Count; g++)
            {
                if (groups[keys[g]] is List<BookModel> group && group.Contains(book))
                {
                    // Each group's slot sorts its pages by rarity (UIInvenEquipPageListSlot.ApplyFilterBooksInStory).
                    var sorted = new List<BookModel>(group);
                    sorted.Sort(SortUtil.EquipPageCompByRarity);
                    int row = (int)(sorted.IndexOf(book) / perLine);
                    float top = y + title + row * line;
                    return new Geometry { Top = top, Bottom = top + line };
                }
                y += Traverse.Create(heights[g]).Field("slotheight").GetValue<float>();
            }
            return null;
        }

        /// <summary>
        /// Scrolls so the book shows, over UiAnimation.ScrollMs, by moving the scroll bar as a drag
        /// does; yields nothing when it already shows (or isn't listed). 'scrolled' reports which.
        /// </summary>
        public static IEnumerator<int> ScrollIntoView(Component list, BookModel book, Action<bool> scrolled)
        {
            Geometry at = OnScreen(list, book) ? null : Locate(list, book);
            Traverse t = Traverse.Create(list);
            float total = t.Field("scrolltotalheight").GetValue<float>();
            if (at == null || total <= 0f)
            {
                scrolled(false);
                yield break;
            }
            scrolled(true);
            Scrollbar bar = t.Field("scrollbar").GetValue<Scrollbar>();
            float view = t.Field("rect").GetValue<RectTransform>().sizeDelta.y;
            // Where the window is now: the groups recycled away above, plus the content's own offset (SetScrollBar).
            float from = t.Field("rect_slotListRoot").GetValue<RectTransform>().anchoredPosition.y;
            IList heights = t.Field("heightdatalist").GetValue<IList>();
            int recycled = t.Field("currentslotcount").GetValue<int>();
            for (int g = 0; g < recycled && g < heights.Count; g++)
            {
                from += Traverse.Create(heights[g]).Field("slotheight").GetValue<float>();
            }
            from = Mathf.Clamp(from, 0f, total);
            // Least scrolling: the row's top at the window's top when it's above, its bottom at the bottom when below.
            float to = at.Top < from ? at.Top : at.Bottom - view;
            to = Mathf.Clamp(to, 0f, total);
            float start = UiAnimation.Now;
            float f;
            do
            {
                if (list == null)
                {
                    yield break;
                }
                f = (UiAnimation.Now - start) * 1000f / UiAnimation.ScrollMs;
                bar.value = Mathf.Lerp(from, to, UiAnimation.Ease(f)) / total;
                t.Method("OnChangeValueScrollBar").GetValue();
                yield return 0;
            }
            while (f < 1f);
        }

        /// <summary>
        /// Clicks the book's slot as the mouse does (the panel's OnClickSlot): it shows the page's buttons and its
        /// preview. False when its slot isn't drawn.
        /// </summary>
        public static bool OpenMenu(Component list, BookModel book)
        {
            UIOriginEquipPageSlot slot = SlotOf(list, book);
            Component panel = FindPanel();
            if (slot == null || panel == null)
            {
                return false;
            }
            Traverse.Create(panel).Method("OnClickSlot", new[] { typeof(UIOriginEquipPageSlot) }).GetValue(slot);
            return true;
        }
    }
}

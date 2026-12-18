using System;
using System.Collections.Generic;
using HarmonyLib;
using RuinaMCP.Mcp;
using UI;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The Passive Attribution window's book list filters, set through its own controls: the chapter filter
    /// (UIStoryGradeFilter) and the detail filter popup (UIPassiveDetailFilterPanel: key page name search, passive
    /// search, passive cost buttons and passive keywords). The popup applies its controls as they change
    /// (OnChangeFilter reads them), with no Confirm, so the controls are set and then read the same way.
    /// Chapter and key page search pick books; cost, keyword and passive search pick passives, and a book stays
    /// listed when any of its passives does (UIPassiveSuccessionBookListPanel.ApplyFilter).
    /// </summary>
    internal static class AttributionFilters
    {
        public static JsonObject Set(JsonObject args)
        {
            UIPassiveSuccessionPopup popup = PassiveAttribution.OpenWindow()
                ?? throw new ToolException("The Passive Attribution window isn't open. See open_passive_attribution.");
            UIPassiveSuccessionBookListPanel list = popup.rightBookListPanel;
            Traverse listT = Traverse.Create(list);
            UIStoryGradeFilter grades = listT.Field("gradeFilterPanel").GetValue<UIStoryGradeFilter>();
            UIPassiveDetailFilterPanel detail = listT.Field("detailFilter").GetValue<UIPassiveDetailFilterPanel>();
            Traverse detailT = Traverse.Create(detail);
            UISearchFilterPanel bookSearch = detailT.Field("bookSearchFilter").GetValue<UISearchFilterPanel>();
            UISearchFilterPanel passiveSearch = detailT.Field("passiveSearchFilter").GetValue<UISearchFilterPanel>();
            UICostFilterPanel costPanel = detailT.Field("costFilterPanel").GetValue<UICostFilterPanel>();
            List<UICostFilterSlot> costSlots = Traverse.Create(costPanel).Field("costSlots").GetValue<List<UICostFilterSlot>>();
            List<UIPassiveDetailFilterSlot> keywordSlots = detailT.Field("detailSlots").GetValue<List<UIPassiveDetailFilterSlot>>();
            List<UIStoryGradeFilterSlot> gradeSlots = Traverse.Create(grades).Field("gradeSlots").GetValue<List<UIStoryGradeFilterSlot>>();

            bool clear = Args.Bool(args, "clear");
            bool changes = clear;
            foreach (string key in new[] { "chapter", "key_page_search", "passive_search", "costs", "keywords" })
            {
                changes |= args.ContainsKey(key);
            }
            if (changes)
            {
                // Check every argument before changing anything.
                List<int> costIndexes = args["costs"] is List<object> costs ? PageFilters.CostIndexes(costs, costSlots) : null;
                List<int> keywordIndexes = args["keywords"] is List<object> keywords ? KeywordIndexes(keywords) : null;
                bool setChapter = args.ContainsKey("chapter");
                UIStoryGradeFilterSlot chapterSlot = null;
                if (setChapter && Convert.ToInt32(args["chapter"]) != 0)
                {
                    int chapter = Convert.ToInt32(args["chapter"]);
                    chapterSlot = gradeSlots.Find(s => (int)s.Grade == chapter && s.isActiveAndEnabled)
                        ?? throw new ToolException("The chapter filter has no chapter " + chapter + " (it shows the chapters reached so far).");
                }

                if (clear)
                {
                    bookSearch.SetData("");
                    passiveSearch.SetData("");
                    costPanel.SetData(new List<int>());
                    keywordSlots.ForEach(s => s.SetToggleOn(false));
                    setChapter = true;
                }
                if (args["key_page_search"] is string bookKey)
                {
                    bookSearch.SetData(bookKey.ToLowerInvariant());
                }
                if (args["passive_search"] is string passiveKey)
                {
                    passiveSearch.SetData(passiveKey.ToLowerInvariant());
                }
                if (costIndexes != null)
                {
                    costPanel.SetData(costIndexes);
                }
                if (keywordIndexes != null)
                {
                    keywordSlots.ForEach(s => s.SetToggleOn(keywordIndexes.Contains(s.detailNum)));
                }
                if (setChapter)
                {
                    gradeSlots.ForEach(s => s.SetToggleOn(s == chapterSlot));
                    Traverse.Create(grades).Field("currentSlot").SetValue(chapterSlot);
                }
                // The popup's own change handler: reads its controls into the filter data, then the list reapplies
                // every filter (UIPassiveSuccessionBookListPanel.OnChangeFilter) and lights the detail button.
                detail.OnChangeFilter();
            }
            return Read(list, detail, costSlots, keywordSlots, grades);
        }

        private static JsonObject Read(UIPassiveSuccessionBookListPanel list, UIPassiveDetailFilterPanel detail, List<UICostFilterSlot> costSlots,
            List<UIPassiveDetailFilterSlot> keywordSlots, UIStoryGradeFilter grades)
        {
            var costs = new List<object>();
            var costOptions = new List<object>();
            for (int i = 0; i < costSlots.Count; i++)
            {
                costOptions.Add(PageFilters.CostLabel(costSlots, i));
                if (costSlots[i].IsOn)
                {
                    costs.Add(PageFilters.CostLabel(costSlots, i));
                }
            }
            var keywords = new List<object>();
            foreach (UIPassiveDetailFilterSlot slot in keywordSlots)
            {
                if (slot.IsOn)
                {
                    keywords.Add(KeywordName(slot.detailNum));
                }
            }
            var keywordOptions = new List<object>();
            foreach (int index in Enum.GetValues(typeof(PassiveFilterDetails)))
            {
                keywordOptions.Add(KeywordName(index));
            }
            List<Grade> chapters = grades.GetStoryGradeFilter();
            // The popup's Open redraws the cost buttons from the applied costs as if they were button indexes
            // (UIPassiveDetailFilterPanel.UpdateFilterSlots), and these buttons start at cost 1, so reopening it
            // lights the next cost up. The list keeps the applied costs until something reapplies the filter.
            List<int> applied = Traverse.Create(detail).Field("detailFilterData").Field("costFilterList").GetValue<List<int>>() ?? new List<int>();
            List<int> lit = Traverse.Create(detail).Field("costFilterPanel").GetValue<UICostFilterPanel>().CheckCostFilter();
            bool costsDiffer = applied.Count != lit.Count || !applied.TrueForAll(lit.Contains);
            List<BookModel> shown = Traverse.Create(list).Field("_currentBookList").GetValue<List<BookModel>>() ?? new List<BookModel>();
            var result = new JsonObject
            {
                { "chapter", chapters.Count > 0 ? (object)(int)chapters[0] : null },
                { "key_page_search", detail.CheckBookSearchKey() ?? "" },
                { "passive_search", detail.CheckPassiveSearchKey() ?? "" },
                { "costs", costs },
                { "keywords", keywords },
                { "options", new JsonObject { { "costs", costOptions }, { "keywords", keywordOptions } } },
                { "listed", shown.Count },
                { "next", "get_passive_attribution lists the books the list shows now." },
            };
            if (costsDiffer)
            {
                result["note"] = "The cost buttons (costs) differ from the costs the list was filtered by ("
                    + string.Join(", ", applied.ConvertAll(c => c.ToString())) + "): reopening the Advanced popup lights the next cost up "
                    + "(a game bug), and the next change applies the lit buttons. Set costs to be sure.";
            }
            return result;
        }

        /// <summary>A keyword toggle's name as the popup shows it (the enum value is its text id).</summary>
        private static string KeywordName(int index)
        {
            return StateReader.Clean(TextDataModel.GetText(Enum.GetName(typeof(PassiveFilterDetails), index), Array.Empty<object>()));
        }

        private static List<int> KeywordIndexes(List<object> picked)
        {
            var indexes = new List<int>();
            foreach (object p in picked)
            {
                string want = Convert.ToString(p, System.Globalization.CultureInfo.InvariantCulture).Trim();
                int found = -1;
                var names = new List<string>();
                foreach (int index in Enum.GetValues(typeof(PassiveFilterDetails)))
                {
                    names.Add(KeywordName(index));
                    if (found < 0 && string.Equals(want, KeywordName(index), StringComparison.OrdinalIgnoreCase))
                    {
                        found = index;
                    }
                }
                if (found < 0)
                {
                    throw new ToolException("'" + want + "' isn't a keyword option. Options: " + string.Join(", ", names) + ".");
                }
                if (!indexes.Contains(found))
                {
                    indexes.Add(found);
                }
            }
            return indexes;
        }
    }
}

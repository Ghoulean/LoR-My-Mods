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
    /// The deck editor's page list filters, set through the game's own filter objects so the screen shows what the
    /// tools report: search (UISearchFilterPanel), cost (UICostFilterPanel), chapter (UIStoryGradeFilter) and the
    /// Advanced popup (UICardListDetailFilterPopup). UIInvenCardListScroll.ApplyFilterAll then rebuilds the list.
    /// </summary>
    internal static class PageFilters
    {
        private static readonly AccessTools.FieldRef<UIInvenCardListScroll, List<DiceCardItemModel>> ListedPages =
            AccessTools.FieldRefAccess<UIInvenCardListScroll, List<DiceCardItemModel>>("_currentCardListForFilter");

        private static readonly AccessTools.FieldRef<UICardListFilter, UICostFilterPanel> CostPanel =
            AccessTools.FieldRefAccess<UICardListFilter, UICostFilterPanel>("costFilterPanel");

        private static readonly AccessTools.FieldRef<UICardListFilter, UISearchFilterPanel> SearchPanel =
            AccessTools.FieldRefAccess<UICardListFilter, UISearchFilterPanel>("SearchFilterPanel");

        private static readonly AccessTools.FieldRef<UICostFilterPanel, List<UICostFilterSlot>> CostSlots =
            AccessTools.FieldRefAccess<UICostFilterPanel, List<UICostFilterSlot>>("costSlots");

        private static readonly AccessTools.FieldRef<UIStoryGradeFilter, List<UIStoryGradeFilterSlot>> GradeSlots =
            AccessTools.FieldRefAccess<UIStoryGradeFilter, List<UIStoryGradeFilterSlot>>("gradeSlots");

        private static readonly AccessTools.FieldRef<UIStoryGradeFilter, UIStoryGradeFilterSlot> GradeCurrent =
            AccessTools.FieldRefAccess<UIStoryGradeFilter, UIStoryGradeFilterSlot>("currentSlot");

        private static readonly AccessTools.FieldRef<UICardListDetailFilterPopup, CardListDetailFilterData> DetailData =
            AccessTools.FieldRefAccess<UICardListDetailFilterPopup, CardListDetailFilterData>("detailFilterData");

        private static readonly AccessTools.FieldRef<UICardListDetailFilterPopup, List<UICardListDetailFilterGroup>> DetailGroups =
            AccessTools.FieldRefAccess<UICardListDetailFilterPopup, List<UICardListDetailFilterGroup>>("Groups");

        // The Advanced popup's groups, in CardListDetailFilterData.GetCheckedIndexList's order.
        private static readonly string[] GroupNames = { "rarity", "dice", "keywords", "abilities", "dice_count" };
        private static readonly Type[] GroupEnums =
        {
            typeof(RarityFilterDetails), typeof(DiceFilterDetails), typeof(BufFilterDetails), typeof(AbilityFilterDetails), typeof(DiceCountFilterDetails),
        };

        /// <summary>The page list of the open deck editor (Combat Pages tab, or the reception setup's page tab).</summary>
        public static UIInvenCardListScroll RequireList()
        {
            // The library's deck editor can stay active behind the reception setup, so the UI phase decides.
            bool setup = UI.UIController.Instance != null && UI.UIController.Instance.CurrentUIPhase == UIPhase.BattleSetting;
            foreach (UIInvenCardListScroll list in SceneObjects.All<UIInvenCardListScroll>())
            {
                if (list.isActiveAndEnabled && list.CardFilter != null && (list.GetComponentInParent<UISettingCardInvenPanel>() != null) == setup)
                {
                    return list;
                }
            }
            throw new ToolException("No combat page list is open. Open a librarian's Combat Pages tab (or the reception setup's combat page editor) first.");
        }

        /// <summary>The pages the list shows now, in its order (filters applied, unusable exclusive pages left out).</summary>
        public static List<DiceCardItemModel> Listed(UIInvenCardListScroll list)
        {
            return new List<DiceCardItemModel>(ListedPages(list) ?? new List<DiceCardItemModel>());
        }

        public static JsonObject Set(JsonObject args)
        {
            UIInvenCardListScroll list = RequireList();
            bool changes = Args.Bool(args, "clear") || args.ContainsKey("search") || args.ContainsKey("costs") || args.ContainsKey("chapter");
            foreach (string group in GroupNames)
            {
                changes |= args.ContainsKey(group);
            }
            if (!changes)
            {
                // Just a read: leaves the Advanced popup's unconfirmed toggles alone.
                return Read(list);
            }
            UICardListFilter filter = list.CardFilter;
            UICardListDetailFilterPopup detail = filter.GetDetailFilter();
            if (detail.IsOpened())
            {
                // Its toggles hold picks not yet confirmed; redrawing them from the filter data would drop those.
                throw new ToolException("The Advanced filter popup is open. Press its Confirm (applies the toggles) or close it first; set_page_filters with no arguments reads the filters.");
            }
            CardListDetailFilterData data = DetailData(detail);
            UICostFilterPanel costPanel = CostPanel(filter);
            List<UICostFilterSlot> costSlots = CostSlots(costPanel);

            // Check every argument before changing anything.
            List<int> costIndexes = args["costs"] is List<object> costs ? CostIndexes(costs, costSlots) : null;
            UIStoryGradeFilterSlot chapterSlot = null;
            bool setChapter = args.ContainsKey("chapter");
            if (setChapter && Convert.ToInt32(args["chapter"]) != 0)
            {
                // 0 shows every chapter (a null argument counts as left out).
                int chapter = Convert.ToInt32(args["chapter"]);
                chapterSlot = GradeSlots(list.GradeFilter).Find(s => (int)s.Grade == chapter && s.isActiveAndEnabled)
                    ?? throw new ToolException("The chapter filter has no chapter " + chapter + " (it shows the chapters reached so far).");
            }
            var detailPicks = new List<int>[GroupNames.Length];
            for (int g = 0; g < GroupNames.Length; g++)
            {
                if (args[GroupNames[g]] is List<object> picked)
                {
                    detailPicks[g] = OptionIndexes(detail, g, picked);
                }
            }

            if (Args.Bool(args, "clear"))
            {
                SearchPanel(filter).Init();
                costPanel.Init();
                foreach (UIStoryGradeFilterSlot slot in GradeSlots(list.GradeFilter))
                {
                    slot.SetToggleOn(false);
                }
                GradeCurrent(list.GradeFilter) = null;
                data.Clear();
            }
            if (args["search"] is string search)
            {
                SearchPanel(filter).SetData(search);
            }
            if (costIndexes != null)
            {
                costPanel.SetData(costIndexes);
            }
            if (setChapter)
            {
                foreach (UIStoryGradeFilterSlot slot in GradeSlots(list.GradeFilter))
                {
                    slot.SetToggleOn(slot == chapterSlot);
                }
                GradeCurrent(list.GradeFilter) = chapterSlot;
            }
            for (int g = 0; g < GroupNames.Length; g++)
            {
                if (detailPicks[g] != null)
                {
                    SetGroup(data, g, detailPicks[g]);
                }
            }
            // The popup's toggles show the data (UICardListDetailFilterPopup.UpdateFilterSlots), then the list is
            // rebuilt and the Cost and Advanced labels highlighted as the game does after a change.
            AccessTools.Method(typeof(UICardListDetailFilterPopup), "UpdateFilterSlots").Invoke(detail, null);
            costPanel.OnChangeFilter();
            filter.OnChangeFilter();
            return Read(list);
        }

        public static JsonObject Read(UIInvenCardListScroll list)
        {
            UICardListFilter filter = list.CardFilter;
            UICardListDetailFilterPopup detail = filter.GetDetailFilter();
            CardListDetailFilterData data = DetailData(detail);
            List<UICostFilterSlot> costSlots = CostSlots(CostPanel(filter));
            var costs = new List<object>();
            for (int i = 0; i < costSlots.Count; i++)
            {
                if (costSlots[i].IsOn)
                {
                    costs.Add(CostLabel(costSlots, i));
                }
            }
            UIStoryGradeFilterSlot chapter = GradeSlots(list.GradeFilter).Find(s => s.IsOn);
            var result = new JsonObject
            {
                { "search", filter.CheckSearchKey() ?? "" },
                { "costs", costs },
                { "chapter", chapter != null ? (object)(int)chapter.Grade : null },
            };
            var options = new JsonObject();
            for (int g = 0; g < GroupNames.Length; g++)
            {
                var on = new List<object>();
                foreach (int index in data.GetCheckedIndexList(g))
                {
                    on.Add(OptionName(detail, g, index));
                }
                result[GroupNames[g]] = on;
                var all = new List<object>();
                foreach (int index in Enum.GetValues(GroupEnums[g]))
                {
                    all.Add(OptionName(detail, g, index));
                }
                options[GroupNames[g]] = all;
            }
            var costOptions = new List<object>();
            for (int i = 0; i < costSlots.Count; i++)
            {
                costOptions.Add(CostLabel(costSlots, i));
            }
            options["costs"] = costOptions;
            result["options"] = options;
            result["listed"] = Listed(list).Count;
            result["next"] = "get_inventory kind=combat_pages listed_only=true lists the pages the list shows, in its order.";
            return result;
        }

        /// <summary>The cost buttons as the screen draws them: "0", "1", ..., with the last one "4+".</summary>
        internal static string CostLabel(List<UICostFilterSlot> slots, int index)
        {
            return slots[index].cost + (index == slots.Count - 1 ? "+" : "");
        }

        internal static List<int> CostIndexes(List<object> costs, List<UICostFilterSlot> slots)
        {
            var indexes = new List<int>();
            foreach (object c in costs)
            {
                string text = Convert.ToString(c, System.Globalization.CultureInfo.InvariantCulture).Trim().TrimEnd('+');
                if (!int.TryParse(text, out int cost))
                {
                    throw new ToolException("Cost '" + c + "' isn't a number.");
                }
                int index = slots.FindIndex(s => s.cost == cost);
                if (index < 0 && slots.Count > 0 && cost > slots[slots.Count - 1].cost)
                {
                    // Higher costs are under the last button ("4+").
                    index = slots.Count - 1;
                }
                if (index < 0)
                {
                    throw new ToolException("The cost filter has no button for " + cost + ".");
                }
                if (!indexes.Contains(index))
                {
                    indexes.Add(index);
                }
            }
            return indexes;
        }

        /// <summary>
        /// An Advanced option's name: the text its toggle shows, else the game's enum name in lower case without
        /// "_Keyword" (Bleeding_Keyword reads "bleeding").
        /// </summary>
        private static string OptionName(UICardListDetailFilterPopup detail, int group, int index)
        {
            List<UICardListDetailFilterGroup> groups = DetailGroups(detail);
            UICardListDetailFilterSlot slot = groups != null && group < groups.Count ? groups[group].detailSlots.Find(s => s.detailNum == index) : null;
            if (slot != null)
            {
                foreach (TMP_Text text in slot.GetComponentsInChildren<TMP_Text>(true))
                {
                    string shown = StateReader.Clean(text.text);
                    if (shown.Length > 0)
                    {
                        return shown;
                    }
                }
            }
            return EnumName(group, index);
        }

        private static string EnumName(int group, int index)
        {
            return Enum.GetName(GroupEnums[group], index).Replace("_Keyword", "").ToLowerInvariant();
        }

        private static List<int> OptionIndexes(UICardListDetailFilterPopup detail, int group, List<object> picked)
        {
            var indexes = new List<int>();
            foreach (object p in picked)
            {
                string want = Convert.ToString(p, System.Globalization.CultureInfo.InvariantCulture).Trim();
                int found = -1;
                foreach (int index in Enum.GetValues(GroupEnums[group]))
                {
                    if (string.Equals(want, OptionName(detail, group, index), StringComparison.OrdinalIgnoreCase)
                        || string.Equals(want, EnumName(group, index), StringComparison.OrdinalIgnoreCase))
                    {
                        found = index;
                        break;
                    }
                }
                if (found < 0)
                {
                    var names = new List<string>();
                    foreach (int index in Enum.GetValues(GroupEnums[group]))
                    {
                        names.Add(OptionName(detail, group, index));
                    }
                    throw new ToolException("'" + want + "' isn't a " + GroupNames[group] + " option. Options: " + string.Join(", ", names) + ".");
                }
                if (!indexes.Contains(found))
                {
                    indexes.Add(found);
                }
            }
            return indexes;
        }

        private static void SetGroup(CardListDetailFilterData data, int group, List<int> indexes)
        {
            switch (group)
            {
                case 0:
                    data.rarityFilterList = indexes.ConvertAll(i => (RarityFilterDetails)i);
                    break;
                case 1:
                    data.diceFilterList = indexes.ConvertAll(i => (DiceFilterDetails)i);
                    break;
                case 2:
                    data.bufFilterList = indexes.ConvertAll(i => (BufFilterDetails)i);
                    break;
                case 3:
                    data.abilityFilterList = indexes.ConvertAll(i => (AbilityFilterDetails)i);
                    break;
                default:
                    data.diceCountFilterList = indexes.ConvertAll(i => (DiceCountFilterDetails)i);
                    break;
            }
        }
    }
}

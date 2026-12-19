using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UI;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The deck editor's page list as drawn: which pages are on screen, scrolling it and typing in its search bar,
    /// so add_to_deck can show a page in the list before it goes into the deck, as a player's scroll or search
    /// would. The list (UIInvenCardListScroll) draws rows of pages and scrolls as GridScroll describes.
    /// Main thread only.
    /// </summary>
    internal static class PageListView
    {
        private static readonly AccessTools.FieldRef<UIInvenCardListScroll, List<DiceCardItemModel>> OriginPages =
            AccessTools.FieldRefAccess<UIInvenCardListScroll, List<DiceCardItemModel>>("_originCardList");

        private static readonly AccessTools.FieldRef<UICardListFilter, UISearchFilterPanel> SearchPanel =
            AccessTools.FieldRefAccess<UICardListFilter, UISearchFilterPanel>("SearchFilterPanel");

        private static readonly AccessTools.FieldRef<UISearchFilterPanel, TMP_InputField> SearchField =
            AccessTools.FieldRefAccess<UISearchFilterPanel, TMP_InputField>("inputField");

        private static readonly AccessTools.FieldRef<UIOriginCardList, List<UIOriginCardSlot>> Slots =
            AccessTools.FieldRefAccess<UIOriginCardList, List<UIOriginCardSlot>>("slotList");

        private static readonly AccessTools.FieldRef<UIEquipDeckCardList, UIOriginCardSlot> GhostSlot =
            AccessTools.FieldRefAccess<UIEquipDeckCardList, UIOriginCardSlot>("AnimationSlot");

        private static readonly AccessTools.FieldRef<UIEquipDeckCardList, Animator> GhostAnimator =
            AccessTools.FieldRefAccess<UIEquipDeckCardList, Animator>("animationSlotAnim");

        /// <summary>The open deck editor's deck panel (the librarian's or the reception setup's), or null.</summary>
        public static UIEquipDeckCardList FindDeck()
        {
            // The library's deck panel can stay active behind the reception setup, and its floating copy would play
            // there, unseen: in setup, take the deck panel of the setup's combat page tab.
            UI.UIController ui = UI.UIController.Instance;
            UILibrarianEquipDeckPanel setupRoot = null;
            if (ui != null && ui.CurrentUIPhase == UIPhase.BattleSetting && ui.GetUIPanel(UIPanelType.BattleSetting) is UIBattleSettingPanel setting)
            {
                setupRoot = setting.EditPanel?.BattleCardPanel?.EquipInfoDeckPanel;
            }
            foreach (UIEquipDeckCardList deck in SceneObjects.All<UIEquipDeckCardList>())
            {
                if (deck.isActiveAndEnabled && (setupRoot == null || deck.rootPanel == setupRoot))
                {
                    return deck;
                }
            }
            return null;
        }

        /// <summary>The slot drawing a page with this id in a page list or the deck panel, or null.</summary>
        public static UIOriginCardSlot SlotShowing(UIOriginCardList list, LorId id)
        {
            List<UIOriginCardSlot> slots = list != null ? Slots(list) : null;
            return slots?.Find(s => s != null && s.gameObject.activeInHierarchy && s.CardModel != null && s.CardModel.GetID() == id);
        }

        /// <summary>
        /// The copy of a page that floats from the page list into the deck when a player clicks a page
        /// (end of UIEquipDeckCardList.InsertCardSlot): the deck panel's animation slot takes the page's look and
        /// place, and its animator plays "RevealInven". Nothing happens if the page isn't drawn in the list.
        /// </summary>
        public static void GhostIntoDeck(UIInvenCardListScroll list, LorId id)
        {
            UIEquipDeckCardList deck = FindDeck();
            UIOriginCardSlot from = SlotShowing(list, id);
            if (deck != null && from != null)
            {
                PlayGhost(deck, from.CardModel, from.transform.position, "RevealInven");
            }
        }

        /// <summary>
        /// The copy that floats from the deck back to the page list when a player clicks a deck page
        /// (UIEquipDeckCardList.RemoveCardSlot, "Reveal"), from where the deck slot was drawn before the removal.
        /// </summary>
        public static void GhostOutOfDeck(UIEquipDeckCardList deck, DiceCardItemModel page, Vector3 from)
        {
            if (deck != null && page != null)
            {
                PlayGhost(deck, page, from, "Reveal");
            }
        }

        private static void PlayGhost(UIEquipDeckCardList deck, DiceCardItemModel page, Vector3 from, string trigger)
        {
            UIOriginCardSlot ghost = GhostSlot(deck);
            Animator animator = GhostAnimator(deck);
            if (ghost == null || animator == null)
            {
                return;
            }
            ghost.SetData(page);
            ghost.transform.position = from;
            animator.SetTrigger(trigger);
        }

        /// <summary>The open deck editor's page list, or null (the tools then skip the visuals).</summary>
        public static UIInvenCardListScroll Find()
        {
            try
            {
                return PageFilters.RequireList();
            }
            catch (Mcp.ToolException)
            {
                return null;
            }
        }

        /// <summary>The page's place in the list as filtered now, or -1 when the filters leave it out.</summary>
        public static int IndexOf(UIInvenCardListScroll list, LorId id)
        {
            return PageFilters.Listed(list).FindIndex(c => c.GetID() == id);
        }

        /// <summary>Whether the page is drawn in the rows the list shows in full.</summary>
        public static bool OnScreen(UIInvenCardListScroll list, LorId id)
        {
            return GridScroll.OnScreen(list, IndexOf(list, id));
        }

        /// <summary>Scrolls the list so the page shows (GridScroll.ScrollIntoView).</summary>
        public static IEnumerator<int> ScrollIntoView(UIInvenCardListScroll list, LorId id, Action<bool> scrolled)
        {
            return GridScroll.ScrollIntoView(list, IndexOf(list, id), PageFilters.Listed(list).Count, scrolled);
        }

        /// <summary>The text in the list's search bar.</summary>
        public static string SearchText(UIInvenCardListScroll list)
        {
            return list.CardFilter.CheckSearchKey() ?? "";
        }

        /// <summary>Puts text in the search bar as typing does (its input field changes; the filter waits for Enter).</summary>
        public static void TypeSearch(UIInvenCardListScroll list, string text)
        {
            SearchField(SearchPanel(list.CardFilter)).text = text;
        }

        /// <summary>Enter in the search bar: the panel takes the field's text as the search and the list refilters.</summary>
        public static void SubmitSearch(UIInvenCardListScroll list)
        {
            SearchPanel(list.CardFilter).OnEditText();
        }

        /// <summary>
        /// Whether searching for key would list the page, the other filters as they are. The game's search
        /// (UIInvenCardListScroll.GetCardBySearchFilterUI) matches the name or the dice and page ability text,
        /// ignoring case only, so it can differ from get_inventory's search (names only, accents ignored).
        /// </summary>
        public static bool SearchWouldList(UIInvenCardListScroll list, LorId id, string key)
        {
            DiceCardItemModel page = OriginPages(list).Find(c => c.GetID() == id);
            if (page == null || (key.Length > 0 && !GameSearchMatches(page, key)))
            {
                return false;
            }
            var one = new List<DiceCardItemModel> { page };
            if (list.GetCardsByDetailFilterUI(list.GetCardsByCostFilterUI(list.GetCardsByGradeFilterUI(one))).Count == 0)
            {
                return false;
            }
            // ApplyFilterAll leaves out pages exclusive to other key pages.
            UnitDataModel unit = UI.UIController.Instance != null ? UI.UIController.Instance.CurrentUnit : null;
            if (page.ClassInfo.optionList.Contains(LOR_DiceSystem.CardOption.OnlyPage) && unit != null && unit.bookItem != null)
            {
                return unit.bookItem.GetOnlyCards().Exists(c => c.id == id);
            }
            return true;
        }

        private static bool GameSearchMatches(DiceCardItemModel page, string key)
        {
            string k = key.ToLower();
            if (page.GetName().ToLower().Contains(k))
            {
                return true;
            }
            BattleCardAbilityDescXmlList descs = Singleton<BattleCardAbilityDescXmlList>.Instance;
            if (page.GetBehaviourList().Exists(d => descs.GetAbilityDesc(d).ToLower().Contains(k)))
            {
                return true;
            }
            return descs.GetAbilityDescString(page.ClassInfo).ToLower().Contains(k);
        }
    }
}

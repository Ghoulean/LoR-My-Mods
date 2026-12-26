using System;
using System.Collections.Generic;
using System.Linq;
using GameSave;
using HarmonyLib;
using LOR_DiceSystem;
using RuinaMCP.Mcp;
using UI;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The library outside battles: what the player owns and how librarians are set up, and the management actions
    /// (key pages, decks, book burning, invitations). Actions call the same model methods and checks as the
    /// library UI does, then save the game the way those screens do on exit. Main thread only.
    /// </summary>
    internal static class Library
    {
        // ---------- reading ----------

        // UISephirahFloor.currentstate: which icon a floor of the tower shows (level-up ready, story waiting, ...).
        private static readonly AccessTools.FieldRef<UISephirahFloor, UISephirahFloor.SephirahState> FloorIconState =
            AccessTools.FieldRefAccess<UISephirahFloor, UISephirahFloor.SephirahState>("currentstate");

        // UITitlePanel: the banner at the top left of the library screens (the chapter's name and the library level
        // gauge, UILibrarySliderPanel), faded in and out with its CanvasGroup.
        private static readonly AccessTools.FieldRef<UITitlePanel, UnityEngine.CanvasGroup> BannerGroup =
            AccessTools.FieldRefAccess<UITitlePanel, UnityEngine.CanvasGroup>("mainTitle");
        private static readonly AccessTools.FieldRef<UITitlePanel, TMPro.TextMeshProUGUI> BannerTitle =
            AccessTools.FieldRefAccess<UITitlePanel, TMPro.TextMeshProUGUI>("mainTitleText");
        private static readonly AccessTools.FieldRef<UITitlePanel, UILibrarySliderPanel> BannerSlider =
            AccessTools.FieldRefAccess<UITitlePanel, UILibrarySliderPanel>("sliderPanel");
        private static readonly AccessTools.FieldRef<UILibrarySliderPanel, TMPro.TextMeshProUGUI> BannerLevel =
            AccessTools.FieldRefAccess<UILibrarySliderPanel, TMPro.TextMeshProUGUI>("txt_leveltxt");

        /// <summary>
        /// What the library's main screens show, and only that, as a player sees it. The floor overview (Sepiroth) is
        /// the tower of floors. A selected floor (Sephirah) adds that floor's panel (UIFloorPanel) and its librarian
        /// list. A librarian's screen (Librarian) keeps only the librarian list. Key pages, decks and owned books
        /// are on other screens (get_librarian, get_inventory), as in the game.
        /// </summary>
        public static JsonObject Overview()
        {
            RequireReadScreen(OverviewScreenOpen(), "the library's main screen (the floors and a floor's librarians)");
            UI.UIController ui = UI.UIController.Instance;
            UIPhase phase = ui.CurrentUIPhase;
            var result = new JsonObject { { "screen", phase.ToString() } };
            JsonObject banner = BannerJson(ui);
            if (banner != null)
            {
                result["banner"] = banner;
            }
            if (phase == UIPhase.Sepiroth || phase == UIPhase.Sephirah)
            {
                result["floors"] = TowerJson(ui);
            }
            LibraryFloorModel floor = LibraryModel.Instance.GetFloor(ui.CurrentSephirah);
            if (floor == null)
            {
                return result;
            }
            if (phase == UIPhase.Sephirah)
            {
                result["selected_floor"] = FloorPanelJson(floor);
            }
            if (phase == UIPhase.Sephirah || phase == UIPhase.Librarian)
            {
                result["librarians"] = LibrarianListJson(floor, ui);
            }
            return result;
        }

        /// <summary>The top-left banner as drawn: the chapter's name and the library level gauge ("MAX" when full).</summary>
        private static JsonObject BannerJson(UI.UIController ui)
        {
            if (!(ui.GetUIPanel(UIPanelType.Title) is UITitlePanel title))
            {
                return null;
            }
            UnityEngine.CanvasGroup group = BannerGroup(title);
            TMPro.TextMeshProUGUI text = BannerTitle(title);
            if (group == null || group.alpha <= 0.05f || text == null || !title.gameObject.activeInHierarchy)
            {
                return null;
            }
            var banner = new JsonObject { { "title", StateReader.Clean(text.text) } };
            UILibrarySliderPanel slider = BannerSlider(title);
            TMPro.TextMeshProUGUI level = slider != null && slider.gameObject.activeInHierarchy ? BannerLevel(slider) : null;
            if (level != null)
            {
                banner["level"] = StateReader.Clean(level.text);
            }
            return banner;
        }

        /// <summary>The tower (UIMainPanel.SephirahFloors): each floor with the icon it shows. A floor that isn't open is dark.</summary>
        private static List<object> TowerJson(UI.UIController ui)
        {
            var floors = new List<object>();
            if (!(ui.GetUIPanel(UIPanelType.Main) is UIMainPanel main) || main.SephirahFloors == null)
            {
                return floors;
            }
            // SephirahFloors holds Keter twice (seen in play: 11 entries for 10 floors), so list each floor once.
            var seen = new HashSet<SephirahType>();
            foreach (UISephirahFloor f in main.SephirahFloors)
            {
                if (f == null || !f.gameObject.activeInHierarchy || !seen.Add(f.sephirah))
                {
                    continue;
                }
                UISephirahFloor.SephirahState state = FloorIconState(f);
                // The overview's tower (Sepiroth) draws every floor as plain "opened", so check the model too.
                if (state == UISephirahFloor.SephirahState.BlackOut || state == UISephirahFloor.SephirahState.Locked
                    || state == UISephirahFloor.SephirahState.Remove || !LibraryModel.Instance.IsOpenedSephirah(f.sephirah))
                {
                    // Dark and unlabeled on screen, but each floor keeps its place in the tower, so a player knows which it is.
                    floors.Add(new JsonObject { { "floor", f.sephirah.ToString() }, { "state", "not_open" } });
                    continue;
                }
                var entry = new JsonObject { { "floor", f.sephirah.ToString() }, { "state", TowerStateName(state) } };
                if (f.sephirah == ui.CurrentSephirah && ui.CurrentUIPhase == UIPhase.Sephirah)
                {
                    entry["selected"] = true;
                }
                floors.Add(entry);
            }
            return floors;
        }

        private static string TowerStateName(UISephirahFloor.SephirahState state)
        {
            switch (state)
            {
                case UISephirahFloor.SephirahState.Opened:
                    return "open";
                case UISephirahFloor.SephirahState.LevelUp:
                    return "level_up_ready";
                case UISephirahFloor.SephirahState.TalkStory:
                    return "story_available";
                case UISephirahFloor.SephirahState.BattleTheBlueReverberation:
                case UISephirahFloor.SephirahState.BattleBlackSilence:
                case UISephirahFloor.SephirahState.BattleTwistedBlue:
                    return "battle_ready";
                default:
                    return state.ToString();
            }
        }

        /// <summary>
        /// The selected floor's panel (UIFloorPanel.OnUpdatePhase): its level, the level-up quests (UIFloorQuestPanel,
        /// shown before the endgame and below the max level), the abnormality pages it has unlocked
        /// (UIAbnormalityPanel: one group per floor level from 2 up to the current one) and, from level 6, its
        /// E.G.O pages (UIEgoCardPanel). Hovering a page shows its text, so the text is included.
        /// </summary>
        private static JsonObject FloorPanelJson(LibraryFloorModel floor)
        {
            var panel = new JsonObject { { "floor", floor.Sephirah.ToString() }, { "level", floor.Level } };
            if (LibraryModel.Instance.PlayHistory.Start_EndContents == 0)
            {
                var quests = new List<object>();
                QuestModel quest = floor.Level < floor.Maxlevel ? floor.GetQuestInfoInProgress() : null;
                if (quest?.missionList != null)
                {
                    foreach (QuestMissionModel mission in quest.missionList)
                    {
                        int goal = mission._xmlInfo != null ? mission._xmlInfo.goal : 1;
                        quests.Add(new JsonObject
                        {
                            { "task", StateReader.Clean(mission.GetDesc()) },
                            { "progress", mission.count < goal
                                ? mission.count + "/" + goal
                                : StateReader.Clean(TextDataModel.GetText("ui_floormain_questalarm_onequestclear")) },
                            { "done", mission.IsFinished() },
                        });
                    }
                }
                panel["level_up_quests"] = quests;
            }
            var groups = new List<object>();
            for (int level = 2; level <= floor.Level; level++)
            {
                List<EmotionCardXmlInfo> cards = Singleton<EmotionCardXmlList>.Instance.GetDataListByLevel(floor.Sephirah, level);
                if (cards == null || cards.Count == 0)
                {
                    continue;
                }
                groups.Add(new JsonObject { { "unlocked_at_level", level }, { "pages", cards.ConvertAll(c => (object)StateReader.EmotionCardJson(c)) } });
            }
            panel["abnormality_pages"] = groups;
            if (floor.Level >= 6)
            {
                List<DiceCardXmlInfo> ego = Singleton<EmotionEgoXmlList>.Instance.GetEgoCardList(floor.Sephirah);
                panel["ego_pages"] = ego != null ? ego.ConvertAll(c => (object)StateReader.CardXmlJson(c)) : new List<object>();
            }
            return panel;
        }

        /// <summary>The floor's librarian list (UICharacterList.InitLibrarianList): portrait and name; a locked librarian is faded with a lock.</summary>
        private static List<object> LibrarianListJson(LibraryFloorModel floor, UI.UIController ui)
        {
            var list = new List<object>();
            List<UnitDataModel> units = floor.GetUnitDataList();
            bool bluePrimary = LibraryModel.Instance.PlayHistory.Start_TheBlueReverberationPrimaryBattle == 1;
            for (int i = 0; i < units.Count; i++)
            {
                UnitDataModel u = units[i];
                var entry = new JsonObject { { "slot", i }, { "name", u.name } };
                if (u.isSephirah)
                {
                    entry["patron"] = true;
                }
                if (u.IsLockUnit() || (bluePrimary && u.isLockUnitForBluePrimary()))
                {
                    entry["locked"] = true;
                }
                if (ui.CurrentUIPhase == UIPhase.Librarian && ui.CurrentUnit == u)
                {
                    entry["selected"] = true;
                }
                list.Add(entry);
            }
            return list;
        }

        /// <summary>
        /// One guest of the act being set up, as the reception setup screen's left panel shows a guest when it's
        /// picked: key page, stats, resistances, passives and deck. Guests the game shows as ??? stay hidden.
        /// </summary>
        public static JsonObject Guest(int index)
        {
            RequireLibraryScreen();
            if (UI.UIController.Instance.CurrentUIPhase != UIPhase.BattleSetting)
            {
                throw new ToolException("Open the reception setup screen first.");
            }
            StageModel model = GameAccess.Stage.GetStageModel();
            StageWaveModel wave = model != null ? GameAccess.Stage.GetCurrentWaveModel() : null;
            List<UnitBattleDataModel> guests = wave != null ? wave.UnitList.FindAll(g => g.unitData != null) : new List<UnitBattleDataModel>();
            if (index < 0 || index >= guests.Count)
            {
                throw new ToolException("No guest " + index + "; library.reception.guests lists " + guests.Count + ".");
            }
            UnitDataModel u = guests[index].unitData;
            if (StateReader.GuestHidden(model, u))
            {
                throw new ToolException("The game shows this guest as ??? and hides its details.");
            }
            var deck = new List<object>();
            foreach (KeyValuePair<LorId, (DiceCardXmlInfo xml, int count)> kv in CountCards(u.GetDeck()))
            {
                JsonObject j = StateReader.CardXmlJson(kv.Value.xml);
                j["count"] = kv.Value.count;
                deck.Add(j);
            }
            return new JsonObject
            {
                { "index", index },
                { "name", u.name },
                { "key_page", u.bookItem != null ? KeyPageFull(u.bookItem) : null },
                { "deck", deck },
            };
        }

        /// <summary>
        /// The librarian at floor/slot, if the open screen's librarian list draws them (get_librarian_appearance).
        /// The same librarians as get_librarian, plus a floor's screen, whose list shows each librarian's figure.
        /// </summary>
        public static UnitDataModel ListedLibrarian(string floorName, int slot)
        {
            RequireReadScreen(LibrarianFiguresOpen(), "a screen with a librarian list (a floor's screen, a librarian's "
                + "screen, their key page or combat page screen, or reception setup)");
            UnitDataModel u = RequireUnit(floorName, slot, out LibraryFloorModel floor);
            RequireListedOnScreen(u, floor);
            return u;
        }

        public static JsonObject Librarian(string floorName, int slot)
        {
            // The floor screen (Sephirah) lists names only; clicking one opens their screen, which shows the details.
            if (PhaseIs(UIPhase.Sephirah))
            {
                throw new ToolException("The floor screen lists only names: select_librarian opens a librarian's screen, "
                    + "where get_librarian then works.");
            }
            RequireReadScreen(LibrarianScreenOpen(), "a screen that shows a librarian's details (a librarian's own screen, "
                + "their key page or combat page screen, or reception setup)");
            UnitDataModel u = RequireUnit(floorName, slot, out LibraryFloorModel floor);
            RequireListedOnScreen(u, floor);
            BookModel book = u.bookItem;
            var deck = new List<object>();
            foreach (KeyValuePair<LorId, (DiceCardXmlInfo xml, int count)> kv in CountCards(u.GetDeck()))
            {
                JsonObject j = StateReader.CardXmlJson(kv.Value.xml);
                j["count"] = kv.Value.count;
                deck.Add(j);
            }
            var result = new JsonObject
            {
                { "floor", floor.Sephirah.ToString() },
                { "slot", slot },
                { "name", u.name },
                { "is_sephirah", u.isSephirah },
                { "key_page", book != null ? KeyPageFull(book) : null },
                { "deck_size", u.GetDeck().Count + "/" + u.GetDeckSize() },
                { "deck", deck },
                { "battle_symbols", BattleSymbols(u) },
            };
            if (book != null && book.IsMultiDeck())
            {
                int current = book.GetCurrentDeckIndex();
                AddStance(result, current);
                result["stance_decks"] = StanceDecks(book);
                result["stance_note"] = "This key page keeps one deck per stance; 'deck' is the " + StanceNames[Math.Max(0, current)]
                    + " deck the editor shows now. Deck tools take '<id>#<stance>' (0 slash, 1 pierce, 2 blunt, 3 guard).";
            }
            return result;
        }

        /// <summary>The battle symbols the Librarian Info tab shows as equipped, by slot.</summary>
        private static List<object> BattleSymbols(UnitDataModel u)
        {
            var list = new List<object>();
            foreach (GiftModel gift in u.giftInventory.GetEquippedList())
            {
                var j = new JsonObject
                {
                    { "slot", Game.BattleSymbols.SlotName(gift.ClassInfo.Position) },
                    // GetName is "prefix postfix", the name the slot and picker show; GiftName is empty for many symbols.
                    { "name", StateReader.Clean(gift.GetName()) },
                    { "effect", StateReader.Clean(gift.GiftDesc) },
                };
                if (!gift.isShowEquipGift)
                {
                    j["hidden"] = true;
                }
                list.Add(j);
            }
            return list;
        }

        public static JsonObject Inventory(string kind, string search, bool listedOnly = false)
        {
            RequireLibraryScreen();
            if (kind != "combat_pages" && kind != "key_pages" && kind != "books")
            {
                throw new ToolException("kind must be combat_pages, key_pages or books.");
            }
            if (!InventoryScreenOpen(kind))
            {
                List<string> open = InventoryKindsOpen();
                throw new ToolException("kind=" + kind + " can only be read while " + InventoryScreenName(kind) + " is open. "
                    + (open.Count > 0 ? "On this screen, kind can be: " + string.Join(", ", open) + "." : "This screen shows no inventory."));
            }
            var items = new List<object>();
            switch (kind)
            {
                case "combat_pages":
                    _lastPageSearch = string.IsNullOrEmpty(search) ? null : search;
                    // listed_only: the page list as the screen shows it, in its order (set_page_filters applied).
                    List<DiceCardItemModel> pages = listedOnly ? PageFilters.Listed(PageFilters.RequireList()) : Singleton<InventoryModel>.Instance.GetCardList();
                    foreach (DiceCardItemModel c in pages)
                    {
                        bool basic = c.ClassInfo.optionList.Contains(CardOption.Basic);
                        if ((c.num <= 0 && !basic && !listedOnly) || !Matches(c.GetName(), search))
                        {
                            continue;
                        }
                        JsonObject j = StateReader.CardXmlJson(c.ClassInfo);
                        // The page list shows at most "x99" (UIInvenCardSlot); saves can hold far more.
                        j["owned_unequipped"] = basic ? "unlimited" : c.num > 99 ? "99+" : (object)c.num;
                        j["rarity"] = c.ClassInfo.Rarity.ToString();
                        AddDeckFit(j, c.ClassInfo);
                        items.Add(j);
                    }
                    break;
                case "key_pages":
                    // listed_only: the centre list as the screen shows it (set_key_page_filters applied).
                    foreach (BookModel b in listedOnly ? KeyPageFilters.Listed() : VisibleKeyPages())
                    {
                        if (!Matches(b.GetName(), search))
                        {
                            continue;
                        }
                        JsonObject j = KeyPageBrief(b);
                        UnitDataModel wearer = KeyPageWearer(b);
                        j["equipped_by"] = wearer != null ? wearer.OwnerSephirah + " " + wearer.name : null;
                        if (b.GetBookMarkState())
                        {
                            j["bookmarked"] = true;
                        }
                        // The states the list's Reinforced and Succeeded filters pick (UIEquipPageScrollList.FilterBookModels).
                        UIPassiveBookEquipType attribution = b.GetPassiveBookState();
                        if (attribution == UIPassiveBookEquipType.Received || attribution == UIPassiveBookEquipType.ReceivedEquip)
                        {
                            j["attribution"] = "received";
                        }
                        else if (attribution == UIPassiveBookEquipType.Give)
                        {
                            j["attribution"] = "given";
                        }
                        items.Add(j);
                    }
                    break;
                case "books":
                    foreach (OwnDropBookModel b in Singleton<DropBookInventoryModel>.Instance.GetBookList())
                    {
                        if (b.num > 0 && b.XmlInfo != null && Matches(b.XmlInfo.Name, search))
                        {
                            items.Add(new JsonObject { { "id", GameAccess.IdText(b.XmlInfo.id) }, { "name", b.XmlInfo.Name }, { "count", b.num }, { "chapter", b.XmlInfo.chapter } });
                        }
                    }
                    break;
                default:
                    break;
            }
            return new JsonObject { { "kind", kind }, { "count", items.Count }, { "items", items } };
        }

        /// <summary>
        /// One combat page as the deck editor shows it when the page is hovered (UIDetailCardSlot): the page, and its
        /// keyword panel (KeywordListUI.Init), which explains the keywords its text uses. Only for pages the open
        /// editor shows: the page list (owned copies) and the librarian's deck, every stance deck included.
        /// </summary>
        public static JsonObject CombatPage(string idText)
        {
            UnitDataModel unit = RequireOpenEditor(Editor.Deck);
            LorId id = ParseId(idText);
            DiceCardXmlInfo xml = ItemXmlDataList.instance.GetCardItem(id, false);
            DiceCardItemModel owned = Singleton<InventoryModel>.Instance.GetCardList().Find(c => c.ClassInfo.id == id);
            bool listed = owned != null && (owned.num > 0 || owned.ClassInfo.optionList.Contains(CardOption.Basic));
            bool inDeck = unit.bookItem != null && (unit.bookItem.IsMultiDeck()
                ? new[] { 0, 1, 2, 3 }.Any(i => unit.bookItem.GetCardListByIndex(i).Exists(c => c.id == id))
                : unit.GetDeck().Exists(c => c.id == id));
            if (xml == null || (!listed && !inDeck))
            {
                throw new ToolException("The combat page screen doesn't show a page with id " + idText.Trim()
                    + ": only the pages in its list (get_inventory kind=combat_pages) and " + unit.name + "'s deck (get_librarian).");
            }
            JsonObject j = StateReader.CardXmlJson(xml);
            j["rarity"] = xml.Rarity.ToString();
            if (owned != null)
            {
                bool basic = xml.optionList.Contains(CardOption.Basic);
                j["owned_unequipped"] = basic ? "unlimited" : owned.num > 99 ? "99+" : (object)owned.num;
            }
            AddDeckFit(j, xml);
            j["keywords"] = KeywordsJson(xml);
            return j;
        }

        /// <summary>The hover's keyword panel, in its order: the page's own keywords, its ability's, then each die's.</summary>
        private static List<object> KeywordsJson(DiceCardXmlInfo xml)
        {
            BattleEffectTextsXmlList texts = Singleton<BattleEffectTextsXmlList>.Instance;
            var seen = new HashSet<string>();
            var list = new List<object>();
            void Add(string keyword)
            {
                string name = texts.GetEffectTextName(keyword);
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(texts.GetEffectTextDesc(keyword)) && seen.Add(keyword))
                {
                    list.Add(new JsonObject { { "name", StateReader.Clean(name) }, { "desc", StateReader.Clean(texts.GetEffectTextDesc(keyword)) } });
                }
            }
            foreach (string keyword in xml.Keywords)
            {
                Add(keyword);
            }
            foreach (string keyword in Singleton<BattleCardAbilityDescXmlList>.Instance.GetAbilityKeywords(xml))
            {
                Add(keyword);
            }
            foreach (DiceBehaviour die in xml.DiceBehaviourList)
            {
                foreach (string keyword in Singleton<BattleCardAbilityDescXmlList>.Instance.GetAbilityKeywords_byScript(die.Script))
                {
                    Add(keyword);
                }
            }
            return list;
        }

        /// <summary>
        /// What the combat page list shows about a page for the deck being edited: exclusive pages (CardOption.OnlyPage)
        /// fit only their own key page, and a deck holds at most Limit copies (UnitDataModel.AddCardFromInventory).
        /// </summary>
        private static void AddDeckFit(JsonObject j, DiceCardXmlInfo xml)
        {
            bool exclusive = xml.optionList.Contains(CardOption.OnlyPage);
            if (exclusive)
            {
                j["exclusive"] = true;
            }
            if (!DeckEditorOpen())
            {
                return;
            }
            UnitDataModel unit = UI.UIController.Instance.CurrentUnit;
            j["in_deck"] = unit.GetDeck().FindAll(x => x.id == xml.id).Count;
            j["deck_limit"] = xml.Limit;
            if (exclusive)
            {
                j["fits_current_key_page"] = unit.bookItem != null && unit.bookItem.GetOnlyCards().Exists(x => x.id == xml.id);
            }
        }

        public static JsonObject KeyPage(int instanceId)
        {
            RequireReadScreen(LibrarianScreenOpen(), "a screen that shows a librarian's key page (a librarian's own screen, "
                + "their key page or combat page screen, or reception setup)");
            BookModel book = RequireKeyPage(instanceId);
            // The key page editor's list shows every key page; elsewhere the game shows only the key pages of the
            // librarians in the screen's list (selecting one shows theirs).
            if (!KeyPageEditorOpen())
            {
                UnitDataModel wearer = KeyPageWearer(book);
                LibraryFloorModel floor = wearer != null ? LibraryModel.Instance.GetFloor(wearer.OwnerSephirah) : null;
                if (wearer == null || floor == null)
                {
                    throw new ToolException("Key pages that nobody wears are shown only in a librarian's key page screen. "
                        + "Here, only the key pages of the librarians in the list are shown.");
                }
                RequireListedOnScreen(wearer, floor);
            }
            JsonObject page = KeyPageFull(book);
            // The deck the page keeps (it goes with the page when it's equipped); the key page list previews it.
            var stored = new List<object>();
            foreach (KeyValuePair<LorId, (DiceCardXmlInfo xml, int count)> kv in CountCards(book.GetCardListFromCurrentDeck()))
            {
                JsonObject j = StateReader.CardXmlJson(kv.Value.xml);
                j["count"] = kv.Value.count;
                stored.Add(j);
            }
            page["stored_deck"] = stored;
            if (book.GetBookMarkState())
            {
                page["bookmarked"] = true;
            }
            return page;
        }

        // UIStoryProgressPanel.iconList: the Invitation screen's story timeline, one icon per story line.
        private static readonly AccessTools.FieldRef<UIStoryProgressPanel, List<UIStoryProgressIconSlot>> TimelineIcons =
            AccessTools.FieldRefAccess<UIStoryProgressPanel, List<UIStoryProgressIconSlot>>("iconList");

        /// <summary>
        /// The receptions on the Invitation screen's story timeline, read from the timeline the game drew
        /// (UIStoryProgressPanel / UIStoryProgressIconSlot.SetSlotData): only the story lines and receptions it
        /// shows. Selecting one fills the table with the books it needs, so those are listed. Its name and act,
        /// librarian and floor counts show only once it has been cleared (UIInvitationStageInfoPanel); before that
        /// the game shows "???" and "?".
        /// </summary>
        public static JsonObject Receptions()
        {
            RequireReadScreen(ReceptionsScreenOpen(), "the Invitation screen");
            UI.UIController ui = UI.UIController.Instance;
            UIStoryProgressPanel timeline = (ui.GetUIPanel(UIPanelType.Invitation) as UIInvitationPanel)?.InvCenterStoryPanel;
            List<UIStoryProgressIconSlot> icons = timeline != null ? TimelineIcons(timeline) : null;
            if (icons == null)
            {
                throw new ToolException("The Invitation screen's story timeline isn't drawn yet. Call wait_for_input.");
            }
            var list = new List<object>();
            foreach (UIStoryProgressIconSlot icon in icons)
            {
                if (icon == null || !icon.gameObject.activeInHierarchy || icon._storyData == null)
                {
                    continue;
                }
                for (int i = 0; i < icon._storyData.Count && i < icon.IconLevels.Length; i++)
                {
                    StageClassInfo stage = icon._storyData[i];
                    if (stage?.invitationInfo == null || icon.IconLevels[i].root == null || !icon.IconLevels[i].root.activeSelf)
                    {
                        continue;
                    }
                    var books = new List<object>();
                    bool haveAll = true;
                    foreach (LorId bookId in stage.invitationInfo.needsBooks)
                    {
                        DropBookXmlInfo info = Singleton<DropBookXmlList>.Instance.GetData(bookId, false);
                        int owned = Singleton<DropBookInventoryModel>.Instance.GetBookCount(bookId);
                        haveAll &= owned > 0;
                        books.Add(new JsonObject { { "id", GameAccess.IdText(bookId) }, { "name", info?.Name ?? "?" }, { "owned", owned } });
                    }
                    JsonObject entry = ShownReception(stage);
                    entry["chapter"] = stage.chapter;
                    AddTimelineRow(entry, icon, stage);
                    entry["books_needed"] = books;
                    entry["have_books"] = haveAll;
                    list.Add(entry);
                }
            }
            return new JsonObject { { "receptions", list }, { "chapter_stories", ChapterStories.List(timeline) } };
        }

        /// <summary>Urban Plague, Urban Nightmare and Star of the City: the grades whose timeline has rows.</summary>
        private const int FirstRowChapter = 4;
        private const int LastRowChapter = 6;

        /// <summary>
        /// Adds 'row' for a reception of a grade laid out in rows: 1 for the bottom row of the grade's block, which
        /// the timeline (drawn bottom to top) reaches first. The rows are the heights of the story line icons the
        /// grade's block holds (each grade is one parent, [Rect]4thPhase and on), hidden icons included, so the
        /// numbers don't change as rows unlock.
        /// </summary>
        internal static void AddTimelineRow(JsonObject entry, UIStoryProgressIconSlot icon, StageClassInfo stage)
        {
            if (stage.chapter < FirstRowChapter || stage.chapter > LastRowChapter || icon.transform.parent == null)
            {
                return;
            }
            UnityEngine.Transform block = icon.transform.parent;
            var heights = new SortedSet<int>();
            for (int i = 0; i < block.childCount; i++)
            {
                UIStoryProgressIconSlot other = block.GetChild(i).GetComponent<UIStoryProgressIconSlot>();
                if (other != null && !other._ischapterIcon)
                {
                    heights.Add(UnityEngine.Mathf.RoundToInt(other.transform.localPosition.y));
                }
            }
            int row = 1;
            int own = UnityEngine.Mathf.RoundToInt(icon.transform.localPosition.y);
            foreach (int h in heights)
            {
                if (h == own)
                {
                    entry["row"] = row;
                    return;
                }
                row++;
            }
        }

        /// <summary>The names get_receptions gives the receptions this timeline icon shows ("???" until cleared).</summary>
        internal static List<string> TimelineIconReceptions(UIStoryProgressIconSlot icon)
        {
            var names = new List<string>();
            if (icon?._storyData == null)
            {
                return names;
            }
            for (int i = 0; i < icon._storyData.Count && i < icon.IconLevels.Length; i++)
            {
                StageClassInfo stage = icon._storyData[i];
                if (stage?.invitationInfo != null && icon.IconLevels[i].root != null && icon.IconLevels[i].root.activeSelf)
                {
                    names.Add(StateReader.Clean((string)ShownReception(stage)["name"]));
                }
            }
            return names;
        }

        /// <summary>A reception's name as get_receptions shows it (??? until it's cleared).</summary>
        internal static string ShownReceptionName(StageClassInfo stage)
        {
            return StateReader.Clean((string)ShownReception(stage)["name"]);
        }

        /// <summary>
        /// A reception as the Invitation screen names it: its name, with its acts, librarians per act and floors,
        /// once cleared; "???" before that (UIInvitationRightMainPanel.SetLowerIconData,
        /// UIInvitationStageInfoPanel). The endgame story lines show their names from the start.
        /// </summary>
        private static JsonObject ShownReception(StageClassInfo stage)
        {
            bool endgame = stage.storyType == UIStoryLine.TheBlueReverberationPrimary.ToString()
                || stage.storyType == UIStoryLine.BlackSilence.ToString()
                || stage.storyType == UIStoryLine.TwistedBlue.ToString()
                || stage.storyType == UIStoryLine.Final.ToString();
            bool cleared = stage.currentState == StoryState.Clear;
            if (!cleared && !endgame)
            {
                return new JsonObject { { "name", "???" }, { "cleared", false } };
            }
            var entry = new JsonObject
            {
                { "stage_id", GameAccess.IdText(stage.id) },
                { "name", Singleton<StageNameXmlList>.Instance.GetName(stage) },
                { "cleared", cleared },
            };
            if (cleared && stage.waveList.Count > 0)
            {
                entry["acts"] = stage.waveList.Count;
                entry["librarians_per_act"] = stage.waveList[0].availableNumber;
                entry["floors"] = stage.floorNum;
            }
            // The episode details (UIInvitationStageInfoPanel, UIEnemyCharacterListPanel.SetEnemyWave) show each
            // act's guests for these same receptions, and the resolvable reward books for cleared ones outside the
            // endgame lines.
            var acts = new List<object>();
            foreach (StageWaveInfo wave in stage.waveList)
            {
                var guests = new List<object>();
                foreach (LorId id in wave.enemyUnitIdList)
                {
                    EnemyUnitClassInfo enemy = Singleton<EnemyUnitClassInfoList>.Instance.GetData(id);
                    guests.Add(enemy != null ? StateReader.Clean(EnemyName(enemy)) : "?");
                }
                acts.Add(guests);
            }
            entry["guests_by_act"] = acts;
            if (cleared && !endgame)
            {
                entry["rewards"] = RewardBooks(stage);
            }
            return entry;
        }

        /// <summary>An enemy's name as UnitDataModel.SetByEnemyUnitClassInfo gives it: mods' own name, else the localized one.</summary>
        private static string EnemyName(EnemyUnitClassInfo enemy)
        {
            if (LorId.IsModId(enemy.workshopID))
            {
                return enemy.name;
            }
            return Singleton<CharactersNameXmlList>.Instance.GetName(enemy.nameId);
        }

        /// <summary>The "Resolvable Rewards" list: every book the reception's guests can drop, as the panel builds it.</summary>
        private static List<object> RewardBooks(StageClassInfo stage)
        {
            var ids = new List<LorId>();
            if (stage.invitationInfo.combine == StageCombineType.BookRecipe && stage.id == 40008)
            {
                // The panel adds this book by hand for this one reception.
                ids.Add(new LorId(240023));
            }
            foreach (StageWaveInfo wave in stage.waveList)
            {
                foreach (LorId id in wave.enemyUnitIdList)
                {
                    EnemyUnitClassInfo enemy = Singleton<EnemyUnitClassInfoList>.Instance.GetData(id);
                    if (enemy == null)
                    {
                        continue;
                    }
                    foreach (EnemyDropItemTable table in enemy.dropTableList)
                    {
                        foreach (EnemyDropItem item in table.dropItemList)
                        {
                            var book = new LorId(enemy.workshopID, item.bookId);
                            if (!ids.Contains(book))
                            {
                                ids.Add(book);
                            }
                        }
                    }
                }
            }
            return ids.ConvertAll(id => (object)new JsonObject
            {
                { "id", GameAccess.IdText(id) },
                { "name", Singleton<DropBookXmlList>.Instance.GetData(id, false)?.Name ?? GameAccess.IdText(id) },
            });
        }

        // ---------- actions ----------

        public static void RequireLibraryScreen()
        {
            if (GameAccess.SceneName() != "library")
            {
                throw new ToolException("This tool only works on the library screens; the current scene is '" + GameAccess.SceneName() + "'.");
            }
        }

        /// <summary>
        /// equip_key_page as steps for MainThread.Poll, as a player does it: the key page list scrolls to the page if
        /// it isn't on screen (then a pause), the page is clicked to show its buttons (then a pause), and Equip is
        /// pressed. A page that can't be equipped is refused before any of that.
        /// </summary>
        public static Func<Step<JsonObject>> EquipKeyPageSteps(int instanceId)
        {
            return UiAnimation.Steps(done => EquipKeyPageRun(instanceId, done));
        }

        private static IEnumerator<int> EquipKeyPageRun(int instanceId, Action<JsonObject> done)
        {
            UnitDataModel unit = RequireOpenEditor(Editor.KeyPage);
            BookModel book = RequireKeyPage(instanceId);
            JsonObject early = CheckEquip(unit, book);
            if (early != null)
            {
                done(early);
                yield break;
            }
            UnityEngine.Component list = KeyPageListView.FindList();
            if (list != null)
            {
                bool scrolled = false;
                IEnumerator<int> scroll = KeyPageListView.ScrollIntoView(list, book, s => scrolled = s);
                while (scroll.MoveNext())
                {
                    yield return scroll.Current;
                }
                if (scrolled)
                {
                    yield return UiAnimation.PauseMs;
                }
                if (list != null && KeyPageListView.OpenMenu(list, book))
                {
                    yield return UiAnimation.PauseMs;
                }
            }
            if (!KeyPageEditorOpen() || UI.UIController.Instance.CurrentUnit != unit)
            {
                throw new ToolException("The key page screen changed before Equip was pressed. Nothing changed.");
            }
            done(PressEquip(unit, book));
        }

        /// <summary>
        /// The refusals equip_key_page gives before anything is shown, and its answers that need no press: null when
        /// the Equip button would be pressed.
        /// </summary>
        private static JsonObject CheckEquip(UnitDataModel unit, BookModel book)
        {
            RequireListSlotClickable(book);
            if (!Singleton<BookInventoryModel>.Instance.GetBookList_equip().Contains(book))
            {
                // A librarian's default page (or The Black Silence's, on Roland) is worn but never in the list.
                throw new ToolException("That key page isn't in the key page list, so it can't be equipped. Nothing changed.");
            }
            if (book.ClassInfo.canNotEquip || !book.CanEquipBookByGivePassive())
            {
                throw new ToolException("This key page can't be equipped (its passive was given away by attribution, or it's not equippable).");
            }
            if (book.owner == unit)
            {
                return new JsonObject { { "ok", true }, { "librarian", unit.name }, { "note", "already equipped" } };
            }
            if (book.owner != null)
            {
                return null;
            }
            // The game shows only the disabled button's text, not why; neither does the refusal.
            if (EquipDisabled(unit, book))
            {
                throw new ToolException("The equip button is disabled for this key page on " + unit.name + " ('"
                    + StateReader.Clean(TextDataModel.GetText("ui_equippage_notequip", Array.Empty<object>())) + "'). Nothing changed.");
            }
            UIMainTutorialManager tutorial = SceneObjects.Singleton<UIMainTutorialManager>();
            if (EquipTutorialPending(tutorial) && tutorial.endEquipPageClickFuncForTutorial == null)
            {
                return StartEquipTutorial(tutorial, book);
            }
            return null;
        }

        /// <summary>Whether a new game's key page tutorial still waits (only the library's key page screen runs it, UIEquipPageInventoryPanel).</summary>
        private static bool EquipTutorialPending(UIMainTutorialManager tutorial)
        {
            return LibraryModel.Instance.PlayHistory.tutorial_EnterEquipPagePanel == 0 && tutorial != null
                && UI.UIController.Instance.CurrentUIPhase == UIPhase.Main_ItemList;
        }

        /// <summary>The Equip button of a key page in the list (UIInvenEquipPageSlot.OnClickEquipButton), after CheckEquip.</summary>
        private static JsonObject PressEquip(UnitDataModel unit, BookModel book)
        {
            if (book.owner != null)
            {
                // On a page someone else wears, the equip button (UIInvenEquipPageSlot.OnClickEquipButton) only takes
                // it off them; equipping it is a second press.
                UnitDataModel previous = book.owner;
                previous.EquipBookForUI(null, false, false);
                if (previous.bookItem == book)
                {
                    // UnitDataModel.EquipBook refuses silently for some librarians (it puts their locked page back on).
                    throw new ToolException("The game didn't take this key page off " + previous.name
                        + ": that librarian's key page can't be changed right now. Nothing changed.");
                }
                previous.appearanceType = Gender.N;
                ReloadModel(previous);
                SaveAndRefresh(previous);
                return new JsonObject
                {
                    { "ok", true },
                    { "unequipped_from", previous.name },
                    { "note", "The page was in use, so the equip button took it off " + previous.name + ". Call equip_key_page again to equip it on " + unit.name + "." },
                };
            }
            UIMainTutorialManager tutorial = SceneObjects.Singleton<UIMainTutorialManager>();
            bool equipTutorial = EquipTutorialPending(tutorial);
            // Same sequence as UIInvenEquipPageSlot.OnClickEquipButton.
            Singleton<LibraryQuestManager>.Instance.OnEquipBook(UI.UIController.Instance.CurrentSephirah, unit, book);
            bool deckShrank = unit.EquipBookForUI(book, false, false);
            unit.appearanceType = Gender.N;
            if (unit.bookItem != book)
            {
                throw new ToolException("The game refused to equip this key page on " + unit.name + ".");
            }
            ReloadModel(unit);
            SaveAndRefresh(unit);
            var r = new JsonObject { { "ok", true }, { "librarian", unit.name }, { "deck_size", unit.GetDeck().Count + "/" + unit.GetDeckSize() } };
            if (equipTutorial && tutorial.endEquipPageClickFuncForTutorial != null)
            {
                // The Equip press the tutorial waits for (end of UIInvenEquipPageSlot.OnClickEquipButton): it marks the
                // tutorial done and opens its last panel.
                tutorial.endEquipPageClickFuncForTutorial(true, _equipTutorialButton);
                _equipTutorialButton = null;
                r["tutorial"] = Tutorials.Read();
                r["next"] = "The key page tutorial's last panel opened: continue_tutorial until it closes.";
            }
            if (deckShrank)
            {
                r["deck_reduced"] = "The new key page has a smaller deck; the extra pages went back to the inventory.";
            }
            return r;
        }

        /// <summary>The Equip button the key page tutorial waits for, as StartEquipTutorial gave it to the game.</summary>
        private static UnityEngine.RectTransform _equipTutorialButton;

        /// <summary>
        /// A new game's first key page click (UIInvenEquipPageSlot.OnClickSlot) opens the key page tutorial's panel
        /// (UIMainTutorialManager.StartEquipPageClickTutorial), which then points at that page's Equip button and waits for
        /// it. equip_key_page doesn't click the list, so it starts the tutorial the way the click would and equips nothing.
        /// </summary>
        private static JsonObject StartEquipTutorial(UIMainTutorialManager tutorial, BookModel book)
        {
            UIEquipPageInventoryPanel panel = UI.UIController.Instance.GetUIPanel(UIPanelType.ItemList) as UIEquipPageInventoryPanel;
            UnityEngine.RectTransform preview = panel?.EquipPagePreviewPanel?.transform as UnityEngine.RectTransform;
            if (preview == null)
            {
                throw new ToolException("The key page screen isn't fully open yet; try again. Nothing changed.");
            }
            UIInvenEquipPageSlot slot = null;
            foreach (UIInvenEquipPageSlot s in SceneObjects.All<UIInvenEquipPageSlot>())
            {
                if (s.isActiveAndEnabled && s.BookDataModel == book)
                {
                    slot = s;
                }
            }
            if (slot != null)
            {
                panel.OnClickSlot(slot);
            }
            _equipTutorialButton = slot != null ? slot.rect_ButtonEquip : preview;
            tutorial.StartEquipPageClickTutorial(preview, _equipTutorialButton);
            return new JsonObject
            {
                { "ok", true },
                { "equipped", false },
                { "tutorial", Tutorials.Read() },
                { "next", "Clicking the page opened the game's key page tutorial instead of equipping. continue_tutorial until its "
                    + "panel closes, then call equip_key_page again with the same page to press Equip." },
            };
        }

        /// <summary>
        /// The X on the librarian's key page panel (UILibrarianInfoInCardPhase.OnClickReleaseToggle): back to the
        /// librarian's starter page. The game shows it on the key page and combat page screens.
        /// </summary>
        public static JsonObject UnequipKeyPage()
        {
            UnitDataModel unit = KeyPageEditorOpen() ? RequireOpenEditor(Editor.KeyPage) : RequireOpenEditor(Editor.Deck);
            if (unit.IsChangeItemLock())
            {
                // Binah, and Roland in The Black Silence's page (which IsBasicBook also counts as a starter page).
                throw new ToolException("The game doesn't take " + unit.name + "'s key page off. Nothing changed.");
            }
            if (unit.IsBasicBook())
            {
                throw new ToolException(unit.name + " already wears their starter key page.");
            }
            if (LibraryModel.Instance.IsClearTheBlueReverberationPrimary(unit.OwnerSephirah))
            {
                throw new ToolException("The game doesn't let this floor's librarians change key pages now. Nothing changed.");
            }
            BookModel previous = unit.bookItem;
            // Press the X itself where its panel shows this librarian: its handler rebuilds the screen (on the combat
            // page screen it re-enters the phase, which redraws the key page header, the info panel and a multi-deck
            // page's stance tabs). Changing the model alone left those showing the old page.
            bool pressed = PressReleaseToggle(unit);
            if (!pressed)
            {
                unit.EquipBookForUI(null, false, false);
            }
            if (unit.bookItem == previous)
            {
                throw new ToolException("The game refused to take this key page off " + unit.name + ". Nothing changed.");
            }
            if (!pressed)
            {
                ReloadModel(unit);
            }
            SaveAndRefresh(unit);
            return new JsonObject { { "ok", true }, { "librarian", unit.name }, { "removed", previous.GetName() }, { "now_wearing", unit.bookItem?.GetName() } };
        }

        private static readonly AccessTools.FieldRef<UILibrarianInfoInCardPhase, UnitDataModel> CardPhaseInfoUnit =
            AccessTools.FieldRefAccess<UILibrarianInfoInCardPhase, UnitDataModel>("unitdata");
        private static readonly AccessTools.FieldRef<UIBattleSettingLibrarianInfoPanel, UnitDataModel> SettingInfoUnit =
            AccessTools.FieldRefAccess<UIBattleSettingLibrarianInfoPanel, UnitDataModel>("unitdata");

        /// <summary>
        /// The key page panel's unequip X (UILibrarianInfoInCardPhase / UIBattleSettingLibrarianInfoPanel
        /// .OnClickReleaseToggle) on the active panel that shows this librarian. False if no such panel is open.
        /// </summary>
        private static bool PressReleaseToggle(UnitDataModel unit)
        {
            foreach (UILibrarianInfoInCardPhase panel in SceneObjects.All<UILibrarianInfoInCardPhase>())
            {
                if (panel.isActiveAndEnabled && CardPhaseInfoUnit(panel) == unit)
                {
                    panel.OnClickReleaseToggle();
                    return true;
                }
            }
            foreach (UIBattleSettingLibrarianInfoPanel panel in SceneObjects.All<UIBattleSettingLibrarianInfoPanel>())
            {
                if (panel.isActiveAndEnabled && SettingInfoUnit(panel) == unit)
                {
                    panel.OnClickReleaseToggle();
                    return true;
                }
            }
            return false;
        }

        /// <summary>The Empty Deck button of a key page in the key page list (UIInvenEquipPageSlot.OnClickEmptyDeckButton).</summary>
        public static JsonObject EmptyKeyPageDeck(int instanceId)
        {
            UnitDataModel unit = RequireOpenEditor(Editor.KeyPage);
            BookModel book = RequireKeyPage(instanceId);
            RequireListSlotClickable(book);
            if (book.IsEmptyDeckAll())
            {
                throw new ToolException("This key page's deck is already empty (the game disables the button).");
            }
            int count = book.GetCardListFromAllDeck().Count;
            book.EmptyDeckToInventoryAll();
            SaveAndRefresh(unit);
            return new JsonObject { { "ok", true }, { "key_page", book.GetName() }, { "pages_returned", count } };
        }

        /// <summary>The Bookmark button of a key page in the key page list (UIInvenEquipPageSlot.OnClickBookMarkButton).</summary>
        public static JsonObject BookmarkKeyPage(int instanceId, bool on)
        {
            UnitDataModel unit = RequireOpenEditor(Editor.KeyPage);
            BookModel book = RequireKeyPage(instanceId);
            RequireListSlotClickable(book);
            if (book.GetBookMarkState() != on)
            {
                book.ResisterBookMark(on);
                SaveAndRefresh(unit);
            }
            return new JsonObject { { "ok", true }, { "key_page", book.GetName() }, { "bookmarked", book.GetBookMarkState() } };
        }

        /// <summary>
        /// The search of the agent's last get_inventory kind=combat_pages call, or null if it had none. add_to_deck
        /// types it in the game's search bar to show a page found that way, as a player would search for it.
        /// </summary>
        private static string _lastPageSearch;

        /// <summary>
        /// add_to_deck as steps for MainThread.Poll. A player has to see a page in the list before clicking it, so
        /// the list shows it first: by typing the agent's last search in the search bar if that found it, else by
        /// scrolling to it, then each copy goes in with a short pause after it. A page already on screen goes in at
        /// once. The tool returns once all of that has played, so the agent sees none of it.
        /// </summary>
        public static Func<Step<JsonObject>> AddToDeckSteps(string cardIdText, int count)
        {
            return UiAnimation.Steps(done => AddToDeckRun(cardIdText, count, done));
        }

        private static IEnumerator<int> AddToDeckRun(string cardIdText, int count, Action<JsonObject> done)
        {
            UnitDataModel unit = RequireOpenEditor(Editor.Deck);
            LorId cardId = SelectStanceDeck(unit, cardIdText, out int? stance);
            DiceCardXmlInfo xml = ItemXmlDataList.instance.GetCardItem(cardId, false) ?? throw new ToolException("No combat page with id " + GameAccess.IdText(cardId) + ".");
            int added = 0;
            string stop = count > 0 ? WhyNotAddable(unit, xml, cardId) : null;
            if (count > 0 && stop == null)
            {
                UIInvenCardListScroll list = PageListView.Find();
                if (list != null && !PageListView.OnScreen(list, cardId))
                {
                    IEnumerator<int> show = ShowPageInList(list, cardId, xml);
                    while (show.MoveNext())
                    {
                        yield return show.Current;
                    }
                }
                for (int i = 0; i < count; i++)
                {
                    if (!DeckEditorOpen() || UI.UIController.Instance.CurrentUnit != unit)
                    {
                        stop = "the deck editor closed";
                        break;
                    }
                    stop = i > 0 ? WhyNotAddable(unit, xml, cardId) : null;
                    if (stop != null)
                    {
                        break;
                    }
                    CardEquipState state = unit.AddCardInDeckFromInventory(xml);
                    if (state != CardEquipState.Equippable)
                    {
                        stop = Explain(state);
                        break;
                    }
                    added++;
                    SaveAndRefresh(unit, deckEdit: true);
                    PageListView.GhostIntoDeck(PageListView.Find(), cardId);
                    yield return UiAnimation.PauseMs;
                }
            }
            var r = new JsonObject { { "librarian", unit.name }, { "added", added }, { "deck_size", unit.GetDeck().Count + "/" + unit.GetDeckSize() } };
            AddStance(r, stance);
            if (stop != null)
            {
                r["stopped_because"] = stop;
            }
            done(r);
        }

        /// <summary>Same checks as UIEquipDeckCardList.InsertCardSlot, before the model's own (AddCardInDeckFromInventory).</summary>
        private static string WhyNotAddable(UnitDataModel unit, DiceCardXmlInfo xml, LorId cardId)
        {
            if (!xml.optionList.Contains(CardOption.Basic) && Singleton<InventoryModel>.Instance.GetCardCount(cardId) <= 0)
            {
                return "no unequipped copies left";
            }
            if (unit.GetDeck().Count >= unit.GetDeckSize())
            {
                return "deck is full (" + unit.GetDeckSize() + ")";
            }
            return null;
        }

        /// <summary>
        /// Brings a page into view in the page list. If the agent's last get_inventory search found the page and
        /// the game's own search would list it too (the two searches differ), the search goes in the search bar a
        /// letter at a time (UiAnimation.KeystrokeMs each), then Enter. If only an earlier search in the bar hides the
        /// page, the bar is erased the same way, then Enter. Then, if the page still isn't on screen, the list scrolls
        /// to it (UiAnimation.ScrollMs). Either way the page then stays on screen for UiAnimation.PauseMs.
        /// A page the filters hide can't be shown; it's added without this.
        /// </summary>
        private static IEnumerator<int> ShowPageInList(UIInvenCardListScroll list, LorId id, DiceCardXmlInfo xml)
        {
            string search = _lastPageSearch;
            if (search != null && Matches(xml.Name, search) && PageListView.SearchText(list) != search
                && PageListView.SearchWouldList(list, id, search))
            {
                for (int n = 1; n <= search.Length; n++)
                {
                    PageListView.TypeSearch(list, search.Substring(0, n));
                    yield return UiAnimation.KeystrokeMs;
                    if (list == null)
                    {
                        yield break;
                    }
                }
                PageListView.SubmitSearch(list);
                if (PageListView.OnScreen(list, id))
                {
                    yield return UiAnimation.PauseMs;
                    yield break;
                }
            }
            string shown = PageListView.SearchText(list);
            if (PageListView.IndexOf(list, id) < 0 && shown.Length > 0 && PageListView.SearchWouldList(list, id, ""))
            {
                // Only the search bar hides the page (an earlier search): erase it a letter at a time, then Enter.
                for (int n = shown.Length - 1; n >= 0; n--)
                {
                    PageListView.TypeSearch(list, shown.Substring(0, n));
                    yield return UiAnimation.KeystrokeMs;
                    if (list == null)
                    {
                        yield break;
                    }
                }
                PageListView.SubmitSearch(list);
                if (PageListView.OnScreen(list, id))
                {
                    yield return UiAnimation.PauseMs;
                    yield break;
                }
            }
            bool scrolled = false;
            IEnumerator<int> scroll = PageListView.ScrollIntoView(list, id, s => scrolled = s);
            while (scroll.MoveNext())
            {
                yield return scroll.Current;
            }
            if (!scrolled)
            {
                yield break;
            }
            yield return UiAnimation.PauseMs;
        }

        /// <summary>
        /// remove_from_deck as steps for MainThread.Poll: each copy comes out as a player's click on it in the deck
        /// does, its copy floating back to the page list (UIEquipDeckCardList.RemoveCardSlot), with a pause after it.
        /// </summary>
        public static Func<Step<JsonObject>> RemoveFromDeckSteps(string cardIdText, int count)
        {
            return UiAnimation.Steps(done => RemoveFromDeckRun(cardIdText, count, done));
        }

        private static IEnumerator<int> RemoveFromDeckRun(string cardIdText, int count, Action<JsonObject> done)
        {
            UnitDataModel unit = RequireOpenEditor(Editor.Deck);
            LorId cardId = SelectStanceDeck(unit, cardIdText, out int? stance);
            DiceCardXmlInfo xml = ItemXmlDataList.instance.GetCardItem(cardId, false) ?? throw new ToolException("No combat page with id " + GameAccess.IdText(cardId) + ".");
            int removed = 0;
            for (int i = 0; i < count; i++)
            {
                if (!DeckEditorOpen() || UI.UIController.Instance.CurrentUnit != unit)
                {
                    break;
                }
                // Where the deck draws the page, before the removal redraws the deck.
                UIEquipDeckCardList deck = PageListView.FindDeck();
                UIOriginCardSlot slot = PageListView.SlotShowing(deck, cardId);
                DiceCardItemModel page = slot != null ? slot.CardModel : null;
                UnityEngine.Vector3 from = slot != null ? slot.transform.position : UnityEngine.Vector3.zero;
                if (!unit.RemoveCardInDeck(xml))
                {
                    break;
                }
                removed++;
                SaveAndRefresh(unit, deckEdit: true);
                PageListView.GhostOutOfDeck(deck, page, from);
                yield return UiAnimation.PauseMs;
            }
            var r = new JsonObject { { "librarian", unit.name }, { "removed", removed }, { "deck_size", unit.GetDeck().Count + "/" + unit.GetDeckSize() } };
            AddStance(r, stance);
            done(r);
        }

        public static JsonObject ClearDeck()
        {
            UnitDataModel unit = RequireOpenEditor(Editor.Deck);
            unit.EmptyDeckToInventory();
            SaveAndRefresh(unit, deckEdit: true);
            var r = new JsonObject { { "ok", true }, { "librarian", unit.name }, { "deck_size", unit.GetDeck().Count + "/" + unit.GetDeckSize() } };
            if (unit.bookItem != null && unit.bookItem.IsMultiDeck())
            {
                // The Empty Deck button empties only the stance deck on screen (BookModel.EmptyDeckToInventory).
                AddStance(r, unit.bookItem.GetCurrentDeckIndex());
                r["note"] = "Only this stance's deck was emptied; the key page's other stance decks are unchanged.";
            }
            return r;
        }

        // ---------- stance decks (BookOption.MultiDeck) ----------
        // One key page (The Purple Tear's) keeps four decks, one per stance; in battle the stance picks the deck
        // (PassiveAbility_250127.ChangeStance_*: GetDeckForBattle(0..3)). The deck editor shows one at a time behind
        // tabs (UIEquipDeckCardList.OnChangeDeckTab). The tools' card ids take '#<stance>' only for such a page, so
        // the API says nothing about it until the agent meets the page.

        private static readonly string[] StanceNames = { "slash", "pierce", "blunt", "guard" };

        private static readonly AccessTools.FieldRef<UIEquipDeckCardList, UICustomTabsController> DeckTabs =
            AccessTools.FieldRefAccess<UIEquipDeckCardList, UICustomTabsController>("deckTabsController");

        /// <summary>
        /// Splits '&lt;card id&gt;#&lt;stance&gt;'. On a multi-deck key page the stance is required, and the editor switches to that
        /// stance's deck tab first, as clicking the tab does, so the edit and the screen agree. Elsewhere it's refused.
        /// </summary>
        private static LorId SelectStanceDeck(UnitDataModel unit, string text, out int? stance)
        {
            stance = null;
            string idText = text.Trim();
            int hash = idText.IndexOf('#');
            string stanceText = null;
            if (hash >= 0)
            {
                stanceText = idText.Substring(hash + 1).Trim();
                idText = idText.Substring(0, hash);
            }
            LorId id = ParseId(idText);
            bool multi = unit.bookItem != null && unit.bookItem.IsMultiDeck();
            if (!multi)
            {
                if (stanceText != null)
                {
                    throw new ToolException("'" + text + "': this key page has a single deck; give the combat page id without '#'.");
                }
                return id;
            }
            if (stanceText == null)
            {
                throw new ToolException(StanceHelp(unit, "'" + text + "' names no stance deck."));
            }
            int s = Array.IndexOf(StanceNames, stanceText.ToLowerInvariant());
            if (s < 0 && (!int.TryParse(stanceText, out s) || s < 0 || s >= StanceNames.Length))
            {
                throw new ToolException(StanceHelp(unit, "'" + stanceText + "' is not a stance."));
            }
            stance = s;
            ShowStanceDeck(unit, s);
            return id;
        }

        private static string StanceHelp(UnitDataModel unit, string problem)
        {
            int current = unit.bookItem.GetCurrentDeckIndex();
            return problem + " " + unit.name + "'s key page (" + StateReader.Clean(unit.bookItem.GetName()) + ") keeps four "
                + "decks, one per stance: in battle the librarian changes stance, and the deck they draw from is that "
                + "stance's deck. Each deck is edited separately (the combat page screen shows them on tabs; it shows the "
                + StanceNames[Math.Max(0, current)] + " deck now). Append the stance to the combat page id: "
                + "'<id>#0' slash, '<id>#1' pierce, '<id>#2' blunt, '<id>#3' guard. get_librarian lists all four decks "
                + "under 'stance_decks'.";
        }

        /// <summary>Selects the stance's deck tab in the open deck editor (falling back to the model alone).</summary>
        private static void ShowStanceDeck(UnitDataModel unit, int stance)
        {
            if (unit.bookItem.GetCurrentDeckIndex() == stance)
            {
                return;
            }
            bool viaTab = false;
            foreach (UIEquipDeckCardList list in SceneObjects.All<UIEquipDeckCardList>())
            {
                if (!list.isActiveAndEnabled)
                {
                    continue;
                }
                UICustomTabsController tabs = DeckTabs(list);
                if (tabs != null && tabs.CustomTabs != null && stance < tabs.CustomTabs.Length)
                {
                    // OnTabChanged -> OnChangeDeckTab: BookModel.ChangeDeck and the deck list redraw.
                    tabs.OnSelectTab(stance);
                    viaTab = true;
                }
            }
            if (!viaTab || unit.bookItem.GetCurrentDeckIndex() != stance)
            {
                unit.bookItem.ChangeDeck(stance);
            }
        }

        private static void AddStance(JsonObject r, int? stance)
        {
            if (stance.HasValue && stance.Value >= 0 && stance.Value < StanceNames.Length)
            {
                r["stance_deck"] = stance.Value + " (" + StanceNames[stance.Value] + ")";
            }
        }

        /// <summary>For a multi-deck key page: every stance's deck, as the editor's tabs show them.</summary>
        private static JsonObject StanceDecks(BookModel book)
        {
            var decks = new JsonObject();
            for (int i = 0; i < StanceNames.Length; i++)
            {
                List<DiceCardXmlInfo> cards = book.GetCardListByIndex(i);
                var list = new List<object>();
                foreach (KeyValuePair<LorId, (DiceCardXmlInfo xml, int count)> kv in CountCards(cards))
                {
                    JsonObject j = StateReader.CardXmlJson(kv.Value.xml);
                    j["count"] = kv.Value.count;
                    list.Add(j);
                }
                decks[i + " (" + StanceNames[i] + ")"] = new JsonObject { { "size", cards.Count + "/" + book.GetDeckSize() }, { "cards", list } };
            }
            return decks;
        }

        /// <summary>
        /// Burns books as a player does on the book-burning screen, one step per frame (for MainThread.Poll): press
        /// each book's + (UIInvenFeedBookSlot.OnClickPlus) once per copy, letting the screen show it for UiAnimation.BurnPerBookMs after
        /// each, then press Burn Books (UIBookPanel.ButtonDownFeedBook), which burns, plays the burning animation and
        /// opens the result screen (UIGachaResultPopup). The step returns what came out.
        /// </summary>
        public static Func<Step<JsonObject>> BurnBooksSteps(List<(LorId id, int count)> books)
        {
            var queue = new Queue<LorId>();
            UIBookPanel panel = null;
            LibraryFloorModel floor = null;
            int total = 0;
            float waitUntil = -1f;
            return () =>
            {
                if (panel == null)
                {
                    panel = StartBurn(books, out floor, out total, out bool alreadyListed);
                    if (!alreadyListed)
                    {
                        foreach ((LorId id, int count) in books)
                        {
                            for (int i = 0; i < count; i++)
                            {
                                queue.Enqueue(id);
                            }
                        }
                    }
                }
                else if (!BurnScreenStillOpen(panel))
                {
                    panel.OnClickAllReleaseButton();
                    throw new ToolException("The book-burning screen changed while the books were being added. Nothing was burned.");
                }
                if (UiAnimation.Now < waitUntil)
                {
                    return Step<JsonObject>.Wait;
                }
                if (queue.Count > 0)
                {
                    LorId id = queue.Dequeue();
                    if (FirstBurnPending())
                    {
                        // The first + press opens the burning tutorial over the screen; Burn waits for a later call.
                        return new Step<JsonObject>(PressFirstPlus(panel, id));
                    }
                    PressPlus(panel, id);
                    waitUntil = UiAnimation.Now + UiAnimation.BurnPerBookMs / 1000f;
                    return Step<JsonObject>.Wait;
                }
                // The game closes the "pick a book" hint only until the first burn, and a grid refresh since the + press
                // (a scroll, a filter) opens it again: close it now, or it stays on screen.
                SceneObjects.Singleton<UIMainAutoTooltipManager>()?.CloseTooltip(UIAutoTooltipType.FeedingBook_CenterDropBook);
                panel.ButtonDownFeedBook();
                if (panel.CurrentAddedBookIdList.Count > 0)
                {
                    // ButtonDownFeedBook returns early only when the key page inventory is full (it shows a popup).
                    panel.OnClickAllReleaseButton();
                    throw new ToolException("The game refused to burn (see 'popup'). Nothing was burned.");
                }
                return new Step<JsonObject>(new JsonObject
                {
                    { "burned", total },
                    { "floor", floor.Sephirah.ToString() },
                    { "obtained", DropsJson(BurnResultDrops()) },
                    { "next", "The burning animation plays (advance skips it), then the result screen shows what was obtained "
                        + "('library.burn_result'). close_burn_result closes it. Call wait_for_input." },
                });
            };
        }

        /// <summary>Checks a burn as the screen allows it and empties the screen's burn list. Changes nothing else.</summary>
        private static UIBookPanel StartBurn(List<(LorId id, int count)> books, out LibraryFloorModel floor, out int total, out bool alreadyListed)
        {
            alreadyListed = false;
            RequireLibraryScreen();
            UI.UIController burnUi = UI.UIController.Instance;
            if (burnUi.CurrentUIPhase != UIPhase.FloorFeedingBookFixed)
            {
                throw new ToolException("Open the book-burning screen first; books burn on the floor selected there.");
            }
            if (BurnResultOpen())
            {
                throw new ToolException("The previous burn is still showing its result. close_burn_result closes it.");
            }
            // The burn button burns on the selected floor (UIBookPanel.ButtonDownFeedBook).
            floor = LibraryModel.Instance.GetFloor(burnUi.CurrentSephirah);
            total = 0;
            var wanted = new Dictionary<LorId, int>();
            foreach ((LorId id, int count) in books)
            {
                if (count <= 0)
                {
                    throw new ToolException("Counts must be positive.");
                }
                if (Singleton<DropBookXmlList>.Instance.GetData(id, false) == null)
                {
                    throw new ToolException("Unknown book id " + GameAccess.IdText(id) + ".");
                }
                total += count;
                wanted[id] = (wanted.TryGetValue(id, out int n) ? n : 0) + count;
                int owned = Singleton<DropBookInventoryModel>.Instance.GetBookCount(id);
                if (owned < wanted[id])
                {
                    throw new ToolException("Book " + GameAccess.IdText(id) + ": you have " + owned + ", not " + wanted[id] + ".");
                }
            }
            if (total == 0 || total > 20)
            {
                throw new ToolException("Burn 1 to 20 books at a time (the game's limit).");
            }
            if (total > 1 && LibraryModel.Instance.PlayHistory.tutorial_SelectOneBook == 0)
            {
                // UIBookPanel.AddFeedingBook_Floor disables every book once one is listed, until the first burn is done.
                throw new ToolException("The first burn takes one book: once one is listed, the game disables every other book "
                    + "(the burning tutorial). Burn one book now. Nothing was done.");
            }
            UIBookPanel panel = RequireBurnScreen();
            if (FirstBurnPending() && panel.CurrentAddedBookIdList.Count == 1 && panel.CurrentAddedBookIdList[0] == books[0].id)
            {
                // An earlier call pressed this book's + and the tutorial it opened is done: what's left is Burn.
                alreadyListed = true;
                return panel;
            }
            // The tool burns exactly the books it's given, so whatever was queued on screen is taken off first.
            panel.OnClickAllReleaseButton();
            return panel;
        }

        /// <summary>Whether the burning tutorial still waits for its first + press (cleared by the first burn).</summary>
        private static bool FirstBurnPending()
        {
            return LibraryModel.Instance.PlayHistory.tutorial_FloorFeedBookFirstClick == 0;
        }

        /// <summary>
        /// The first + press of a new game's first burn, through the button's own handler (UIInvenFeedBookSlot.OnClickPlus),
        /// which opens the burning tutorial's panel (UIMainTutorialManager.StartFeedBookTutorial) over the screen.
        /// </summary>
        private static JsonObject PressFirstPlus(UIBookPanel panel, LorId id)
        {
            if (panel.invenFeedBookList.GetBookSlotById(id) is UIInvenFeedBookSlot slot && slot.isActiveAndEnabled)
            {
                slot.OnClickPlus(null);
            }
            else
            {
                PressPlus(panel, id);
                SceneObjects.Singleton<UIMainAutoTooltipManager>().CloseTooltip(UIAutoTooltipType.FeedingBook_CenterDropBook);
                SceneObjects.Singleton<UIMainTutorialManager>().StartFeedBookTutorial();
            }
            if (!panel.CurrentAddedBookIdList.Contains(id))
            {
                throw new ToolException("The burning screen didn't list the book. Nothing was burned.");
            }
            return new JsonObject
            {
                { "burned", 0 },
                { "listed", StateReader.Clean(Singleton<DropBookXmlList>.Instance.GetData(id, false)?.Name ?? GameAccess.IdText(id)) },
                { "tutorial", Tutorials.Read() },
                { "next", "The book is on the burn list, and the game's burning tutorial opened over the screen. continue_tutorial "
                    + "until it closes, then call burn_books again with the same book to press Burn." },
            };
        }

        private static bool BurnScreenStillOpen(UIBookPanel panel)
        {
            UI.UIController ui = UI.UIController.Instance;
            return GameAccess.SceneName() == "library" && ui != null && ui.CurrentUIPhase == UIPhase.FloorFeedingBookFixed
                && ui.GetUIPanel(UIPanelType.Book) == panel && !BurnResultOpen() && !Flow.PopupOpen();
        }

        /// <summary>
        /// A book's + button (UIInvenFeedBookSlot.OnClickPlus): adds one copy to the burn list and lowers the count on
        /// the book's tile, if the grid's current page shows it.
        /// </summary>
        private static void PressPlus(UIBookPanel panel, LorId id)
        {
            UISoundManager.instance?.PlayEffectSound(UISoundType.Ui_BookApply);
            if (!panel.AddFeedingBook_Floor(id))
            {
                panel.OnClickAllReleaseButton();
                throw new ToolException("The burning screen refused to add more books. Nothing was burned.");
            }
            if (panel.invenFeedBookList.GetBookSlotById(id) is UIInvenFeedBookSlot slot && slot.isActiveAndEnabled)
            {
                slot.SetRemainNumber(1);
            }
        }

        private static readonly AccessTools.FieldRef<UIGachaResultPopup, List<BookDropResult>> GachaDrops =
            AccessTools.FieldRefAccess<UIGachaResultPopup, List<BookDropResult>>("DropList");

        /// <summary>The burn result screen (UIGachaResultPopup) is open, or the burning animation before it plays.</summary>
        public static bool BurnResultOpen()
        {
            return GachaPlaying() || (UIGachaResultPopup.Instance != null && UIGachaResultPopup.Instance.gameObject.activeSelf);
        }

        private static List<BookDropResult> BurnResultDrops()
        {
            UIGachaResultPopup popup = UIGachaResultPopup.Instance;
            return popup != null ? GachaDrops(popup) ?? new List<BookDropResult>() : new List<BookDropResult>();
        }

        /// <summary>What the burn result screen shows: the pages obtained, key pages first, as it lists them.</summary>
        public static JsonObject BurnResult()
        {
            if (UIGachaResultPopup.Instance == null || !UIGachaResultPopup.Instance.gameObject.activeSelf || GachaPlaying())
            {
                return null;
            }
            return new JsonObject { { "obtained", DropsJson(BurnResultDrops()) } };
        }

        /// <summary>The result screen's Confirm button (UIGachaResultPopup.OnClickConfirm).</summary>
        public static JsonObject CloseBurnResult()
        {
            RequireBurnScreen();
            if (GachaPlaying())
            {
                throw new ToolException("The burning animation is still playing. Call wait_for_input (or advance to skip it), then try again.");
            }
            if (UIGachaResultPopup.Instance == null || !UIGachaResultPopup.Instance.gameObject.activeSelf)
            {
                throw new ToolException("No burn result is showing.");
            }
            UIGachaResultPopup.Instance.OnClickConfirm();
            return new JsonObject { { "closed", true }, { "next", "Back on the book-burning screen. Call wait_for_input." } };
        }

        private static List<object> DropsJson(List<BookDropResult> results)
        {
            var got = new List<object>();
            foreach (BookDropResult r in results)
            {
                if (r.itemType == DropItemType.Card)
                {
                    DiceCardXmlInfo card = ItemXmlDataList.instance.GetCardItem(r.id, false);
                    got.Add(new JsonObject { { "type", "combat_page" }, { "id", GameAccess.IdText(r.id) }, { "name", card?.Name ?? "?" }, { "discarded_over_limit", r.hasLimit } });
                }
                else
                {
                    BookModel kp = Singleton<BookInventoryModel>.Instance.GetBookListAll().Find(b => b.instanceId == r.bookInstanceId);
                    got.Add(new JsonObject { { "type", "key_page" }, { "id", GameAccess.IdText(r.id) }, { "instance_id", r.bookInstanceId }, { "name", kp?.GetName() ?? "?" } });
                }
            }
            return got;
        }

        private static UIBookPanel RequireBurnScreen()
        {
            RequireLibraryScreen();
            UI.UIController ui = UI.UIController.Instance;
            if (ui.CurrentUIPhase != UIPhase.FloorFeedingBookFixed || !(ui.GetUIPanel(UIPanelType.Book) is UIBookPanel panel))
            {
                throw new ToolException("Open the book-burning screen first.");
            }
            return panel;
        }

        /// <summary>A book the burning screen's grid shows: one you own at least one copy of.</summary>
        private static DropBookXmlInfo RequireOwnedBook(LorId id)
        {
            DropBookXmlInfo xml = Singleton<DropBookXmlList>.Instance.GetData(id, false);
            if (xml == null || Singleton<DropBookInventoryModel>.Instance.GetBookCount(id) <= 0)
            {
                throw new ToolException("You have no copy of book " + GameAccess.IdText(id) + "; the screen lists only books you own. See get_inventory kind=books.");
            }
            return xml;
        }

        /// <summary>
        /// The reward table the burning screen shows for a book (UIShowUsingBookInfoPanel.ShowBookInfoData): each key
        /// page and combat page it can still give, with how many are left of the total.
        /// </summary>
        public static JsonObject BookRewards(LorId id)
        {
            RequireBurnScreen();
            DropBookXmlInfo xml = RequireOwnedBook(id);
            var keyPages = new List<object>();
            var combatPages = new List<object>();
            foreach (DropBoxCount box in Singleton<DropBoxListModel>.Instance.GetEquipDropBoxCountInfoTable(xml.id))
            {
                BookDropItemInfo item = box.itemInfo;
                if (item.itemType == DropItemType.Card)
                {
                    DiceCardXmlInfo card = ItemXmlDataList.instance.GetCardItem(item.id, false);
                    combatPages.Add(new JsonObject { { "id", GameAccess.IdText(item.id) }, { "name", card?.Name ?? "?" }, { "left", box.remain }, { "total", box.max } });
                }
                else if (item.itemType == DropItemType.Equip)
                {
                    BookXmlInfo page = Singleton<BookXmlList>.Instance.GetData(item.id, true);
                    keyPages.Add(new JsonObject { { "id", GameAccess.IdText(item.id) }, { "name", page?.Name ?? "?" }, { "left", box.remain }, { "total", box.max } });
                }
            }
            return new JsonObject
            {
                { "book", new JsonObject { { "id", GameAccess.IdText(xml.id) }, { "name", xml.Name } } },
                { "key_pages", keyPages },
                { "combat_pages", combatPages },
            };
        }

        /// <summary>
        /// The burning screen's Reset Rewards button for a book: shows the book in the reward panel, as hovering it
        /// does, then presses the button, which asks for confirmation in the game's popup. Showing the book first
        /// matters: the game's own confirm handler fails if the panel holds a book only from an earlier hover.
        /// </summary>
        public static JsonObject ResetBookRewards(LorId id)
        {
            UIBookPanel panel = RequireBurnScreen();
            DropBookXmlInfo xml = RequireOwnedBook(id);
            if (Flow.PopupOpen())
            {
                throw new ToolException("A popup is already open; answer it first.");
            }
            panel.DropBookInfoPanel.ShowBookInfoData(xml);
            panel.DropBookInfoPanel.OnClickRewardRestButton();
            return new JsonObject
            {
                { "book", xml.Name },
                { "next", "The game asks for confirmation in a popup (see 'popup'; answer_popup yes resets, no keeps the table)." },
            };
        }

        /// <summary>The books queued with the screen's own controls (UIBookPanel.CurrentAddedBookIdList), by name.</summary>
        public static List<object> BurnList()
        {
            var list = new List<object>();
            UI.UIController ui = UI.UIController.Instance;
            if (ui == null || ui.CurrentUIPhase != UIPhase.FloorFeedingBookFixed || !(ui.GetUIPanel(UIPanelType.Book) is UIBookPanel panel))
            {
                return list;
            }
            var counts = new Dictionary<LorId, int>();
            var order = new List<LorId>();
            foreach (LorId id in panel.CurrentAddedBookIdList)
            {
                if (!counts.ContainsKey(id))
                {
                    counts[id] = 0;
                    order.Add(id);
                }
                counts[id]++;
            }
            foreach (LorId id in order)
            {
                string name = Singleton<DropBookXmlList>.Instance.GetData(id, false)?.Name ?? "?";
                list.Add(new JsonObject { { "id", GameAccess.IdText(id) }, { "name", name }, { "count", counts[id] } });
            }
            return list;
        }

        /// <summary>
        /// Sends an invitation with these books: UIInvitationRightMainPanel.SendInvitation's checks, then what
        /// ConfirmSendInvitation does. The game then plays any opening story and opens the reception setup screen.
        /// </summary>
        /// <summary>The Invitation screen's timeline: a chapter icon's part (ChapterStories.Play).</summary>
        public static JsonObject PlayChapterStory(int chapter, int part)
        {
            UI.UIController ui = UI.UIController.Instance;
            if (GameAccess.SceneName() != "library" || ui.CurrentUIPhase != UIPhase.Invitation)
            {
                throw new ToolException("Open the Invitation screen first; in the Credenza, play_credenza_story kind=chapter plays these.");
            }
            if (Flow.PopupOpen())
            {
                throw new ToolException("A popup is already open; answer it first.");
            }
            UIStoryProgressPanel timeline = (ui.GetUIPanel(UIPanelType.Invitation) as UIInvitationPanel)?.InvCenterStoryPanel;
            return new JsonObject { { "ok", true }, { "playing", ChapterStories.Play(timeline, chapter, part) } };
        }

        /// <summary>
        /// send_invitation with books, as steps for MainThread.Poll. Every check runs first, so a refused or dry run
        /// shows nothing. Then the books go on the invitation left to right as a player puts them there: the slot is
        /// clicked (UIInvitationBookSlot.OnPointerClick, which opens the book list), the book is picked from the list
        /// (UIInvitationPanel.ApplySlotIdByDropBookInv), and the slot plays its flip (the "Full" trigger) before the
        /// next. Books already on the table that don't belong are taken off first. Then the invitation is sent.
        /// </summary>
        public static Func<Step<JsonObject>> SendInvitationSteps(List<LorId> bookIds, bool dryRun, bool workshop, string workshopStage)
        {
            return UiAnimation.Steps(done => SendInvitationRun(bookIds, dryRun, workshop, workshopStage, done));
        }

        /// <summary>After a slot is clicked, while the book list shows, before the book is picked.</summary>
        private const int InvitationListMs = 150;

        /// <summary>After a book goes on the table, so its slot's flip plays out before the next.</summary>
        private const int InvitationFlipMs = 400;

        private static IEnumerator<int> SendInvitationRun(List<LorId> bookIds, bool dryRun, bool workshop, string workshopStage, Action<JsonObject> done)
        {
            JsonObject checkedResult = CheckInvitation(bookIds, dryRun, workshop, workshopStage, out StageClassInfo stage, out List<DropBookXmlInfo> books);
            if (stage == null)
            {
                done(checkedResult);
                yield break;
            }
            UI.UIController ui = UI.UIController.Instance;
            UIInvitationPanel invitation = ui.GetUIPanel(UIPanelType.Invitation) as UIInvitationPanel;
            UIInvitationRightMainPanel right = invitation?.InvRightMainPanel;
            List<UIInvitationBookSlot> slots = right?.invitationbookSlots?.FindAll(x => x != null && x.gameObject.activeInHierarchy);
            if (slots != null && slots.Count >= bookIds.Count)
            {
                // Left to right as the table shows them.
                slots.Sort((a, b) => a.transform.position.x.CompareTo(b.transform.position.x));
                bool fixedSlots = invitation.CurrentApplyState != InvitationApply_State.Normal;
                List<LorId> onTable = slots.ConvertAll(x => x.Appliedbookid);
                bool already = true;
                for (int i = 0; i < slots.Count; i++)
                {
                    LorId want = i < bookIds.Count ? bookIds[i] : LorId.None;
                    already &= fixedSlots ? true : onTable[i] == want;
                }
                if (fixedSlots)
                {
                    // A timeline reception's slots each want one book: the books go into the slots that want them.
                    already = bookIds.TrueForAll(id => slots.Exists(x => x.Appliedbookid == id));
                }
                if (!already)
                {
                    if (!fixedSlots)
                    {
                        // Take off what's on the table first (a right click on a slot: RightSelectedBook), right to left.
                        for (int i = slots.Count - 1; i >= 0; i--)
                        {
                            if (slots[i].AppliedBook != null)
                            {
                                RequireInvitationScreen(invitation);
                                right.RightSelectedBook(slots[i]);
                                yield return UiAnimation.PauseMs;
                            }
                        }
                    }
                    var used = new HashSet<UIInvitationBookSlot>();
                    for (int i = 0; i < bookIds.Count; i++)
                    {
                        LorId id = bookIds[i];
                        UIInvitationBookSlot slot = fixedSlots
                            ? slots.Find(x => !used.Contains(x) && x.NeedBookId == id)
                            : slots[i];
                        if (slot == null)
                        {
                            continue;
                        }
                        used.Add(slot);
                        if (fixedSlots && slot.Appliedbookid == id)
                        {
                            continue;
                        }
                        RequireInvitationScreen(invitation);
                        // The click on the slot opens the book list for it.
                        CloseInvitationHints();
                        right.LeftSelectedBook(slot);
                        yield return InvitationListMs;
                        RequireInvitationScreen(invitation);
                        // Picking the book puts it in the slot (its flip plays) and closes the list.
                        CloseInvitationHints();
                        invitation.ApplySlotIdByDropBookInv(id);
                        yield return InvitationFlipMs;
                    }
                }
            }
            RequireInvitationScreen(invitation);
            done(Dispatch(ui, stage, books, checkedResult));
        }

        private static readonly AccessTools.FieldRef<UIInvitationRightMainPanel, UnityEngine.GameObject> SendHighlight =
            AccessTools.FieldRefAccess<UIInvitationRightMainPanel, UnityEngine.GameObject>("ob_tutorialSendButtonhighlight");

        /// <summary>
        /// Until the first reception is cleared, the Invitation screen shows hints that point at the next click, and
        /// the click handlers (UIInvitationBookSlot and UIInvitationDropBookSlot.OnPointerClick) close them. The tool
        /// calls what those handlers call, so it closes the hints itself, or they stay on screen into the reception.
        /// </summary>
        private static void CloseInvitationHints()
        {
            if (!LibraryModel.Instance.IsClearRats())
            {
                SceneObjects.Singleton<UIMainAutoTooltipManager>()?.AllCloseTooltip();
            }
        }

        private static void RequireInvitationScreen(UIInvitationPanel invitation)
        {
            if (GameAccess.SceneName() != "library" || UI.UIController.Instance.CurrentUIPhase != UIPhase.Invitation || invitation == null || Flow.PopupOpen())
            {
                throw new ToolException("The Invitation screen changed while the books were being put on the table. Nothing was sent.");
            }
        }

        public static JsonObject SendInvitation(List<LorId> bookIds, bool dryRun, bool workshop, string workshopStage)
        {
            JsonObject result = CheckInvitation(bookIds, dryRun, workshop, workshopStage, out StageClassInfo stage, out List<DropBookXmlInfo> books);
            return stage == null ? result : Dispatch(UI.UIController.Instance, stage, books, result);
        }

        /// <summary>
        /// send_invitation's checks. Returns the result so far; 'stage' is set only when the invitation can go
        /// (otherwise the result is a dry run's or a Workshop list's answer).
        /// </summary>
        private static JsonObject CheckInvitation(List<LorId> bookIds, bool dryRun, bool workshop, string workshopStage, out StageClassInfo sendStage, out List<DropBookXmlInfo> sendBooks)
        {
            sendStage = null;
            sendBooks = null;
            UI.UIController ui = UI.UIController.Instance;
            if (GameAccess.SceneName() != "library" || ui.CurrentUIPhase != UIPhase.Invitation)
            {
                throw new ToolException("Open the Invitation screen first (the game hosts receptions from there).");
            }
            if (bookIds.Count < 1 || bookIds.Count > 3)
            {
                throw new ToolException("An invitation takes 1 to 3 books.");
            }
            var books = new List<DropBookXmlInfo>();
            var needed = new Dictionary<LorId, int>();
            foreach (LorId id in bookIds)
            {
                DropBookXmlInfo xml = Singleton<DropBookXmlList>.Instance.GetData(id, false) ?? throw new ToolException("Unknown book id " + GameAccess.IdText(id) + ".");
                books.Add(xml);
                needed[id] = needed.TryGetValue(id, out int n) ? n + 1 : 1;
            }
            foreach (KeyValuePair<LorId, int> kv in needed)
            {
                // The table only takes books from the inventory, so more copies than owned can't be placed.
                if (Singleton<DropBookInventoryModel>.Instance.GetBookCount(kv.Key) < kv.Value)
                {
                    throw new ToolException("You don't have " + kv.Value + " of book " + GameAccess.IdText(kv.Key) + " to place on the table.");
                }
            }
            StageClassInfo stage;
            if (workshop)
            {
                stage = WorkshopRecipe(books, workshopStage, out JsonObject choices);
                if (choices != null)
                {
                    if (dryRun)
                    {
                        choices["dry_run"] = true;
                        return choices;
                    }
                    throw new ToolException("These books make " + ((List<object>)choices["workshop_choices"]).Count
                        + " Workshop receptions; the game asks which in a list. Pick one with workshop_stage (a stage_id from dry_run's workshop_choices). Nothing was sent.");
                }
            }
            else
            {
                stage = Singleton<StageClassInfoList>.Instance.GetDataFromBooks(books);
            }
            // With books on the table, the screen names the reception they make once it has been cleared, and shows
            // "???" otherwise, including when they make none (UIInvitationRightMainPanel.SetLowerIconData).
            JsonObject result = stage != null ? ShownReception(stage) : new JsonObject { { "name", "???" } };
            if (workshop)
            {
                result["workshop"] = true;
            }
            if (dryRun)
            {
                result["dry_run"] = true;
                return result;
            }

            // The send button (UIInvitationRightMainPanel.OnClickSendButton) shows the same "closed" popup whether
            // the books make no reception, one from a later chapter, or one that needs another cleared first.
            bool closed = stage == null || LibraryModel.Instance.GetChapter() < stage.chapter
                || stage.extraCondition.needClearStageList.Exists(id => LibraryModel.Instance.ClearInfo.GetClearCount(id) == 0);
            if (closed)
            {
                throw new ToolException("The game refused with its popup: '" + StateReader.Clean(TextDataModel.GetText("ui_popup_closedStage"))
                    + "'. Nothing was sent.");
            }
            if (LibraryModel.Instance.PlayHistory.Start_TheBlueReverberationPrimaryBattle == 1)
            {
                throw new ToolException("The Reverberation Ensemble is in progress; its battles start from the library's floors (start_ensemble_battle).");
            }
            sendStage = stage;
            sendBooks = books;
            return result;
        }

        /// <summary>What UIInvitationRightMainPanel.ConfirmSendInvitation does once the books are on the table.</summary>
        private static JsonObject Dispatch(UI.UIController ui, StageClassInfo stage, List<DropBookXmlInfo> books, JsonObject result)
        {
            // The send button turns its tutorial highlight off and closes the hints (UIInvitationRightMainPanel.
            // SendInvitation). Before PrepareBattle, which can open the setup screen's own tutorial at once.
            UIInvitationRightMainPanel right = (ui.GetUIPanel(UIPanelType.Invitation) as UIInvitationPanel)?.InvRightMainPanel;
            if (right != null)
            {
                SendHighlight(right)?.SetActive(false);
            }
            CloseInvitationHints();
            Singleton<LibraryQuestManager>.Instance.OnSendInvitation(stage.id);
            ui.PrepareBattle(stage, books);
            UISoundManager.instance.PlayEffectSound(UISoundType.Ui_Invite);
            result["sent"] = true;
            result["next"] = "Any opening story plays (advance / skip_story), then the reception setup screen opens ('library.reception'): "
                + "choose_reception_floor, set_reception_librarians, then start_reception. Call wait_for_input.";
            return result;
        }

        /// <summary>
        /// The reception books make with the Invitation screen's Workshop toggle on (UIInvitationRightMainPanel.GetBookRecipe):
        /// the Workshop mods' receptions those books are a recipe for, or the game's own one when there are none. When
        /// several match, the game opens a list (UIInvitationRightCustomPanel, titled by each stage's name) to pick from;
        /// workshopStage picks, and otherwise choices holds that list.
        /// </summary>
        private static StageClassInfo WorkshopRecipe(List<DropBookXmlInfo> books, string workshopStage, out JsonObject choices)
        {
            choices = null;
            StageClassInfoList stages = Singleton<StageClassInfoList>.Instance;
            if (!stages.IsSubscribeWorkshopInv())
            {
                // UIInvitationRightMainPanel.Open shows the toggle only when a Workshop mod adds receptions.
                throw new ToolException("The Invitation screen has no Workshop toggle: no loaded mod adds receptions. Send without workshop.");
            }
            List<StageClassInfo> matches = stages.GetWorkshopDataFromBooks(books);
            if (matches == null || matches.Count == 0)
            {
                if (workshopStage != null)
                {
                    throw new ToolException("These books make no Workshop reception, so there is no list to pick from. Send without workshop_stage.");
                }
                return stages.GetDataFromBooks(books);
            }
            if (workshopStage != null)
            {
                StageClassInfo picked = matches.Find(s => GameAccess.IdText(s.id) == workshopStage);
                if (picked == null)
                {
                    throw new ToolException("workshop_stage '" + workshopStage + "' isn't one of the receptions these books make: "
                        + string.Join(", ", matches.ConvertAll(s => GameAccess.IdText(s.id))) + ".");
                }
                return picked;
            }
            if (matches.Count == 1)
            {
                return matches[0];
            }
            var list = new List<object>();
            foreach (StageClassInfo s in matches)
            {
                list.Add(new JsonObject { { "stage_id", GameAccess.IdText(s.id) }, { "name", StateReader.Clean(s.stageName ?? "") } });
            }
            choices = new JsonObject { { "workshop", true }, { "name", "???" }, { "workshop_choices", list } };
            return null;
        }

        /// <summary>
        /// Starts an endgame reception (the Reverberation Ensemble, Black Silence, the Twisted Reverberation, the
        /// Head), which takes no books. The game hosts these from their timeline icon: clicking it
        /// (UIStoryProgressIconSlot.ClickMainIcon) puts the Invitation panel in that reception's state, and its
        /// own button (UIInvitationRightMainPanel.OnClickSendButtonForBlue) asks for confirmation in a popup. This
        /// does the same two steps; the popup's answer stays with the agent, as it would with the player.
        /// </summary>
        public static JsonObject SendEndgameInvitation(string stageIdText, bool dryRun)
        {
            UI.UIController ui = UI.UIController.Instance;
            if (GameAccess.SceneName() != "library" || ui.CurrentUIPhase != UIPhase.Invitation)
            {
                throw new ToolException("Open the Invitation screen first (the game hosts receptions from there).");
            }
            if (Flow.PopupOpen())
            {
                throw new ToolException("A popup is already open; answer it first.");
            }
            LorId stageId = ParseId(stageIdText);
            UIInvitationPanel invitation = ui.GetUIPanel(UIPanelType.Invitation) as UIInvitationPanel;
            List<UIStoryProgressIconSlot> icons = invitation?.InvCenterStoryPanel != null ? TimelineIcons(invitation.InvCenterStoryPanel) : null;
            if (icons == null)
            {
                throw new ToolException("The Invitation screen's story timeline isn't drawn yet. Call wait_for_input.");
            }
            UIStoryProgressIconSlot icon = icons.Find(i => i != null && i.gameObject.activeInHierarchy && i._storyData != null
                && i._storyData.Exists(s => s != null && s.id == stageId));
            StageClassInfo stage = icon?._storyData.Find(s => s.id == stageId);
            if (stage == null)
            {
                throw new ToolException("Stage " + stageIdText + " isn't on the timeline. get_receptions lists the receptions it shows.");
            }
            InvitationApply_State wanted = EndgameState(stage.storyType);
            if (wanted == InvitationApply_State.Normal)
            {
                throw new ToolException(ShownReceptionName(stage) + " takes books: send it with book_ids.");
            }
            // ClickMainIcon ignores the Ensemble's icon while it's in progress; its battles start from the library's
            // floor '!' icons instead (start_ensemble_battle).
            if (wanted == InvitationApply_State.TheBlueReverberation && LibraryModel.Instance.IsBlueClearMidway())
            {
                throw new ToolException("The Reverberation Ensemble is in progress; its battles start from the library (start_ensemble_battle).");
            }
            JsonObject result = ShownReception(stage);
            if (dryRun)
            {
                result["dry_run"] = true;
                return result;
            }
            // Clicking the icon again deselects it, so only click while it isn't the selected one.
            if (invitation.InvCenterStoryPanel.currentSlot != icon || invitation.InvRightMainPanel.currentinvState != wanted)
            {
                icon.ClickMainIcon();
            }
            if (invitation.InvRightMainPanel.currentinvState != wanted)
            {
                throw new ToolException("Selecting " + ShownReceptionName(stage) + " on the timeline didn't take. Nothing was sent.");
            }
            invitation.InvRightMainPanel.OnClickSendButtonForBlue();
            result["sent"] = true;
            result["next"] = "The game asks for confirmation in a popup (see 'popup'): answer_popup yes starts it, no cancels.";
            return result;
        }

        /// <summary>
        /// A floor's battle '!' icon inside the Reverberation Ensemble (UISephirahFloor.OnXEvent, which calls
        /// UIMainPanel.OnClickStartTheBlueReverberationPrimaryBattle): the game asks in a popup whether to begin the
        /// reception on that floor, and yes opens the reception setup screen. Only a floor whose icon shows
        /// (get_library's 'battle_ready') takes it, as only those icons can be clicked.
        /// </summary>
        public static JsonObject StartEnsembleBattle(string floorName)
        {
            RequireLibraryScreen();
            if (LibraryModel.Instance.PlayHistory.Start_TheBlueReverberationPrimaryBattle != 1)
            {
                throw new ToolException("The Reverberation Ensemble isn't in progress. Start it from the Invitation screen (send_invitation with its stage_id).");
            }
            if (Flow.PopupOpen())
            {
                throw new ToolException("A popup is already open; answer it first.");
            }
            LibraryFloorModel floor = RequireFloor(floorName);
            UIMainPanel main = RequireTower();
            UISephirahFloor icon = Array.Find(main.SephirahFloors, f => f != null && f.sephirah == floor.Sephirah && f.gameObject.activeInHierarchy);
            if (icon == null || FloorIconState(icon) != UISephirahFloor.SephirahState.BattleTheBlueReverberation)
            {
                throw new ToolException("The " + floor.Sephirah + " floor shows no battle icon: get_library lists the floors that are 'battle_ready'.");
            }
            main.OnClickStartTheBlueReverberationPrimaryBattle(floor.Sephirah - SephirahType.Malkuth);
            return new JsonObject
            {
                { "floor", floor.Sephirah.ToString() },
                { "next", "The game asks in a popup whether to begin the reception (see 'popup'): answer_popup yes opens the reception "
                    + "setup screen ('library.reception'), then set_reception_librarians and start_reception." },
            };
        }

        /// <summary>
        /// After the Ensemble, the tower's endgame battle icon (UISephirahFloor.OnPointerClick in its BattleBlackSilence or
        /// BattleTwistedBlue state): Keter's floor for The Black Silence (UIMainPanel.OnClickStartBlackSilence), any floor for
        /// the final stages (UIMainPanel.OnClickLowerBattleEnter). Either asks in a popup first.
        /// </summary>
        public static JsonObject StartEndgameBattle()
        {
            RequireLibraryScreen();
            if (LibraryModel.Instance.IsBlueClearMidway())
            {
                // After a midway stop the way back in is the selected floor panel's lower button
                // (UIFloorPanel.EndBattleInBlueButton, labelled to re-enter); yes starts The Black Silence's stage.
                UIFloorPanel panel = RequireEndgameFloorPanel();
                if (!FloorPanelLowerButton(panel).activeInHierarchy)
                {
                    throw new ToolException("The floor panel shows no button to go back in. Nothing happened.");
                }
                panel.EndBattleInBlueButton();
                return new JsonObject
                {
                    { "battle", "black_silence" },
                    { "next", "The game asks in a popup whether to go back in (see 'popup'): answer_popup yes starts The Black Silence's stage." },
                };
            }
            UIMainPanel main = RequireTower();
            UISephirahFloor icon = Array.Find(main.SephirahFloors, f => f != null && f.gameObject.activeInHierarchy
                && (FloorIconState(f) == UISephirahFloor.SephirahState.BattleBlackSilence || FloorIconState(f) == UISephirahFloor.SephirahState.BattleTwistedBlue));
            if (icon == null)
            {
                throw new ToolException("The tower shows no endgame battle icon (The Black Silence on Keter's floor, or the final stages): "
                    + "get_library lists the floors that are 'battle_ready'. Inside the Reverberation Ensemble, use start_ensemble_battle.");
            }
            bool blackSilence = FloorIconState(icon) == UISephirahFloor.SephirahState.BattleBlackSilence;
            if (blackSilence)
            {
                main.OnClickStartBlackSilence();
            }
            else
            {
                main.OnClickLowerBattleEnter();
            }
            if (!Flow.PopupOpen())
            {
                throw new ToolException("The game didn't ask to begin the battle; nothing happened.");
            }
            return new JsonObject
            {
                { "battle", blackSilence ? "black_silence" : "final" },
                { "next", "The game asks in a popup whether to begin (see 'popup'). answer_popup yes plays any opening story, then "
                    + (blackSilence ? "opens the reception setup screen ('library.reception')." : "starts the battle.") + " Call wait_for_input." },
            };
        }

        /// <summary>The library's tower of floors (the floor overview or a selected floor), or a refusal.</summary>
        private static UIMainPanel RequireTower()
        {
            UI.UIController ui = UI.UIController.Instance;
            if ((ui.CurrentUIPhase != UIPhase.Sephirah && ui.CurrentUIPhase != UIPhase.Sepiroth)
                || !(ui.GetUIPanel(UIPanelType.Main) is UIMainPanel main) || main.SephirahFloors == null)
            {
                throw new ToolException("The library's tower of floors isn't shown (the current screen is '" + CurrentPhaseName()
                    + "'). Open The Library from the left menu first.");
            }
            return main;
        }

        /// <summary>
        /// A floor's level-up icon in the tower (UISephirahFloor in its LevelUp state calls UIMainPanel.OnClickLevelUp):
        /// the floor's next abnormality battle, or its Realization once those are done (CheckCreatureBossBattle).
        /// The game asks in a popup first; yes starts the battle at once with the floor's librarians
        /// (UIController.OnClickStartCreatureStage), without a reception setup screen.
        /// </summary>
        public static JsonObject StartAbnormalityBattle(string floorName)
        {
            RequireLibraryScreen();
            if (LibraryModel.Instance.PlayHistory.Start_TheBlueReverberationPrimaryBattle == 1)
            {
                throw new ToolException("Inside the Reverberation Ensemble the floors show its battles instead: start_ensemble_battle.");
            }
            if (Flow.PopupOpen())
            {
                throw new ToolException("A popup is already open; answer it first.");
            }
            LibraryFloorModel floor = RequireFloor(floorName);
            UIMainPanel main = RequireTower();
            UISephirahFloor icon = Array.Find(main.SephirahFloors, f => f != null && f.sephirah == floor.Sephirah && f.gameObject.activeInHierarchy);
            if (icon == null || FloorIconState(icon) != UISephirahFloor.SephirahState.LevelUp)
            {
                throw new ToolException("The " + floor.Sephirah + " floor shows no level-up icon: get_library lists the floors that are 'level_up_ready'.");
            }
            main.OnClickLevelUp(floor.Sephirah - SephirahType.Malkuth);
            return new JsonObject
            {
                { "floor", floor.Sephirah.ToString() },
                { "next", "The game asks in a popup whether to enter the battle (see 'popup'; the first one ever plays a story first). "
                    + "answer_popup yes starts it at once with the floor's librarians, as their key pages and decks are now." },
            };
        }

        private static readonly System.Reflection.MethodInfo PlayTalkStory = AccessTools.Method(typeof(UISephirahFloor), "talkEvent");

        /// <summary>
        /// Clicks a floor's Small Story icon in the library's tower (UISephirahFloor.OnClickTalkIconInEvent, which calls
        /// talkEvent): the floor's next Small Story (101_1_N, LibraryModel.GetEpNumberTalkStory) plays at once.
        /// </summary>
        public static JsonObject StartSmallStory(string floorName)
        {
            RequireLibraryScreen();
            if (LibraryModel.Instance.PlayHistory.Start_EndContents == 1)
            {
                throw new ToolException("After the Reverberation Ensemble begins the floors show no Small Stories; the Credenza replays those "
                    + "already seen (play_credenza_story).");
            }
            if (Flow.PopupOpen())
            {
                throw new ToolException("A popup is already open; answer it first.");
            }
            LibraryFloorModel floor = RequireFloor(floorName);
            UIMainPanel main = RequireTower();
            UISephirahFloor icon = Array.Find(main.SephirahFloors, f => f != null && f.sephirah == floor.Sephirah && f.gameObject.activeInHierarchy);
            if (icon == null || FloorIconState(icon) != UISephirahFloor.SephirahState.TalkStory)
            {
                throw new ToolException("The " + floor.Sephirah + " floor shows no Small Story icon: get_library lists the floors that are 'story_available'.");
            }
            UISoundManager.instance.PlayEffectSound(UISoundType.Ui_Click);
            PlayTalkStory.Invoke(icon, null);
            return new JsonObject
            {
                { "floor", floor.Sephirah.ToString() },
                { "next", "The Small Story starts. Call wait_for_input, then play it like any story (awaiting=story)." },
            };
        }

        // UIFloorPanel's endgame buttons: the lower button ('Forfeit Reception' inside the Ensemble) and the cleared
        // floor's button to fight its battle again.
        private static readonly AccessTools.FieldRef<UIFloorPanel, UnityEngine.GameObject> FloorPanelLowerButton =
            AccessTools.FieldRefAccess<UIFloorPanel, UnityEngine.GameObject>("ob_EndBlueBattleRoot");
        private static readonly AccessTools.FieldRef<UIFloorPanel, UnityEngine.GameObject> FloorPanelReplayButton =
            AccessTools.FieldRefAccess<UIFloorPanel, UnityEngine.GameObject>("ob_FloorInitBattleButtonPanel");

        /// <summary>
        /// The selected floor panel's 'Forfeit Reception' button inside an endgame reception (UIFloorPanel.EndBattleInBlueButton):
        /// the game warns in a popup that the progress so far is lost, and yes leaves.
        /// </summary>
        public static JsonObject ForfeitEndgameReception()
        {
            UIFloorPanel panel = RequireEndgameFloorPanel();
            if (LibraryModel.Instance.IsBlueClearMidway())
            {
                // After a midway stop the same button goes back in instead (UIAlarmPopup's BackTheBlueReverberationPrimary).
                throw new ToolException("After the midway stop this floor panel button goes back into the endgame, it doesn't forfeit: "
                    + "start_endgame_battle presses it. Nothing happened.");
            }
            if (LibraryModel.Instance.PlayHistory.Start_EndContents < 1 || !FloorPanelLowerButton(panel).activeInHierarchy)
            {
                throw new ToolException("There's no endgame reception to forfeit: the floor panel shows no 'Forfeit Reception' button.");
            }
            panel.EndBattleInBlueButton();
            return new JsonObject
            {
                { "next", "The game warns in a popup that the progress so far will be lost (see 'popup'): answer_popup yes forfeits, no stays." },
            };
        }

        /// <summary>
        /// A cleared Ensemble floor's button to fight its battle again (UIFloorPanel.InitBluePrimaryBattleButton): the
        /// game asks in a popup, and yes resets the floor's progress so its battle icon returns. It shows only on the
        /// selected floor's panel, so the floor must be selected (select it in the tower).
        /// </summary>
        public static JsonObject ReplayEnsembleFloor()
        {
            UIFloorPanel panel = RequireEndgameFloorPanel();
            if (!FloorPanelReplayButton(panel).activeInHierarchy)
            {
                throw new ToolException("The " + UI.UIController.Instance.CurrentSephirah + " floor's panel shows no button to fight again: "
                    + "it shows only for a floor whose Ensemble battle has been won.");
            }
            panel.InitBluePrimaryBattleButton();
            return new JsonObject
            {
                { "floor", UI.UIController.Instance.CurrentSephirah.ToString() },
                { "next", "The game asks for confirmation in a popup (see 'popup'): answer_popup yes resets the floor, and its battle '!' returns." },
            };
        }

        private static UIFloorPanel RequireEndgameFloorPanel()
        {
            RequireLibraryScreen();
            if (Flow.PopupOpen())
            {
                throw new ToolException("A popup is already open; answer it first.");
            }
            UI.UIController ui = UI.UIController.Instance;
            if (ui.CurrentUIPhase != UIPhase.Sephirah || !(ui.GetUIPanel(UIPanelType.FloorInfo) is UIFloorPanel panel) || !panel.gameObject.activeInHierarchy)
            {
                throw new ToolException("Select a floor first: this button is on the selected floor's panel.");
            }
            return panel;
        }

        /// <summary>The Invitation panel's state for an endgame story line (UIInvitationPanel.SetApplyState); Normal for the others.</summary>
        private static InvitationApply_State EndgameState(string storyType)
        {
            if (storyType == UIStoryLine.TheBlueReverberationPrimary.ToString())
            {
                return InvitationApply_State.TheBlueReverberation;
            }
            if (storyType == UIStoryLine.BlackSilence.ToString())
            {
                return InvitationApply_State.BlackSilence;
            }
            if (storyType == UIStoryLine.TwistedBlue.ToString())
            {
                return InvitationApply_State.TwistedBlue;
            }
            if (storyType == UIStoryLine.Final.ToString())
            {
                return InvitationApply_State.TheHead;
            }
            return InvitationApply_State.Normal;
        }

        // ---------- helpers ----------

        private enum Editor
        {
            Deck,
            KeyPage,
        }

        /// <summary>
        /// The librarian whose deck or key page editor is open, as the game's own editors act on: the librarian's
        /// combat page screen (Librarian_CardList) or key page screen (Main_ItemList), or the matching tab of the
        /// reception setup's edit panel. Both edit UIController.CurrentUnit. Without this, an agent could change
        /// any librarian from any screen, which no player can.
        /// </summary>
        private static UnitDataModel RequireOpenEditor(Editor editor)
        {
            RequireLibraryScreen();
            UI.UIController ui = UI.UIController.Instance;
            if (!IsEditorOpen(editor))
            {
                throw new ToolException(editor == Editor.Deck
                    ? "Open a librarian's combat page (deck) editing screen first. This tool works there, for the librarian shown there."
                    : "Open a librarian's key page screen first. This tool works there, for the librarian shown there.");
            }
            return ui.CurrentUnit;
        }

        /// <summary>
        /// Whether the key page screen's equip button is disabled for an unworn page, as UIInvenEquipPageSlot.
        /// SetOperatingPanel decides. Equipping anyway would reach UnitDataModel.EquipBook's silent fallbacks (it
        /// can strip the librarian's current page instead).
        /// </summary>
        private static bool EquipDisabled(UnitDataModel unit, BookModel book)
        {
            // The Red Mist's page is Gebura's alone; some librarians' pages are locked; and during the Ensemble a
            // cleared floor's pages can't change.
            return (book.ClassInfo.id == 250022 && !unit.IsGebura())
                || unit.IsChangeItemLock()
                || (LibraryModel.Instance.PlayHistory.Start_TheBlueReverberationPrimaryBattle == 1
                    && LibraryModel.Instance.IsClearTheBlueReverberationPrimary(unit.OwnerSephirah));
        }

        // ---------- which screens the read tools belong to ----------
        // A read tool stands for what one screen shows, so it works only while such a screen is open, like the
        // edit tools. Without this an agent could inspect the whole library from anywhere, which no player can.

        private static void RequireReadScreen(bool open, string screen)
        {
            RequireLibraryScreen();
            if (!open)
            {
                throw new ToolException("This tool only works while " + screen + " is open; the current screen is '"
                    + CurrentPhaseName() + "'.");
            }
        }

        private static string CurrentPhaseName()
        {
            UI.UIController ui = UI.UIController.Instance;
            return ui != null ? ui.CurrentUIPhase.ToString() : "none";
        }

        private static bool PhaseIs(params UIPhase[] phases)
        {
            UI.UIController ui = UI.UIController.Instance;
            return GameAccess.SceneName() == "library" && ui != null && Array.IndexOf(phases, ui.CurrentUIPhase) >= 0;
        }

        /// <summary>The library's home screens: the floor overview (Sepiroth) and a floor with its librarians.</summary>
        public static bool OverviewScreenOpen()
        {
            return PhaseIs(UIPhase.Sepiroth, UIPhase.Sephirah, UIPhase.Librarian);
        }

        /// <summary>Screens that show librarians with their key pages and decks.</summary>
        public static bool LibrarianScreenOpen()
        {
            return PhaseIs(UIPhase.Librarian, UIPhase.Librarian_CardList, UIPhase.Main_ItemList, UIPhase.BattleSetting);
        }

        /// <summary>
        /// Screens whose librarian list draws each librarian's figure: a floor's screen (its list's portraits) and the
        /// screens get_librarian works on.
        /// </summary>
        public static bool LibrarianFiguresOpen()
        {
            return PhaseIs(UIPhase.Sephirah) || LibrarianScreenOpen();
        }

        public static bool ReceptionsScreenOpen()
        {
            return PhaseIs(UIPhase.Invitation);
        }

        /// <summary>
        /// Each inventory kind is listed by one kind of screen: combat pages by the deck editor, key pages by the key
        /// page editor, books by the Invitation and book burning screens.
        /// </summary>
        public static bool InventoryScreenOpen(string kind)
        {
            switch (kind)
            {
                case "combat_pages":
                    return DeckEditorOpen();
                case "key_pages":
                    return KeyPageEditorOpen();
                case "books":
                    return PhaseIs(UIPhase.Invitation, UIPhase.FloorFeedingBookFixed);
                default:
                    return false;
            }
        }

        public static List<string> InventoryKindsOpen()
        {
            var kinds = new List<string>();
            foreach (string kind in new[] { "combat_pages", "key_pages", "books" })
            {
                if (InventoryScreenOpen(kind))
                {
                    kinds.Add(kind);
                }
            }
            return kinds;
        }

        private static string InventoryScreenName(string kind)
        {
            switch (kind)
            {
                case "combat_pages":
                    return "a librarian's combat page (deck) editing screen";
                case "key_pages":
                    return "a librarian's key page screen";
                default:
                    return "the Invitation or book burning screen";
            }
        }

        public static UnitDataModel RequireDeckEditor()
        {
            return RequireOpenEditor(Editor.Deck);
        }

        public static UnitDataModel RequireKeyPageEditor()
        {
            return RequireOpenEditor(Editor.KeyPage);
        }

        public static BookModel RequireKeyPageById(int instanceId)
        {
            return RequireKeyPage(instanceId);
        }

        /// <summary>Saves, and redraws the open librarian's key page or deck screen, after a change made outside the editors' own tools.</summary>
        public static void SaveAndRefreshKeyPages()
        {
            SaveAndRefresh(UI.UIController.Instance.CurrentUnit);
        }

        public static bool DeckEditorOpen()
        {
            return IsEditorOpen(Editor.Deck);
        }

        public static bool KeyPageEditorOpen()
        {
            return IsEditorOpen(Editor.KeyPage);
        }

        private static bool IsEditorOpen(Editor editor)
        {
            UI.UIController ui = UI.UIController.Instance;
            if (GameAccess.SceneName() != "library" || ui == null || ui.CurrentUnit == null)
            {
                return false;
            }
            UIPhase own = editor == Editor.Deck ? UIPhase.Librarian_CardList : UIPhase.Main_ItemList;
            if (ui.CurrentUIPhase == own)
            {
                return true;
            }
            UIBattleSettingEditTap tab = editor == Editor.Deck ? UIBattleSettingEditTap.BattleCard : UIBattleSettingEditTap.EquipPage;
            return ui.CurrentUIPhase == UIPhase.BattleSetting && ui.GetUIPanel(UIPanelType.BattleSetting) is UIBattleSettingPanel setting
                && setting.EditPanel != null && setting.EditPanel.isOpen && setting.EditPanel.CurrentState == tab;
        }

        /// <summary>
        /// Saves a librarian edit the way the screens do: they don't write the save on each change (a write of the
        /// whole save, megabytes late in the game, freezes the game for a moment) but set a flag, and save once when
        /// the screen closes or the UI phase changes (UIEquipDeckCardList.changed, saved by OnExitWindow and
        /// UICardPanel; isSaveCheck on the key page panels).
        /// Reception setup saves nothing on an edit: its deck list sets the same 'changed' flag (saved on the next UI
        /// phase change), and its key page slots clear isSaveCheck instead of setting it
        /// (UISettingInvenEquipPageSlot / LeftSlot), so a key page change is written by the next save, at the latest
        /// when the reception ends (StageController.GameOver).
        /// </summary>
        private static void MarkUnsaved(bool deckEdit)
        {
            bool marked = false;
            UI.UIController ui = UI.UIController.Instance;
            if (ui != null && ui.CurrentUIPhase == UIPhase.BattleSetting)
            {
                if (deckEdit)
                {
                    foreach (UIEquipDeckCardList deck in SceneObjects.All<UIEquipDeckCardList>())
                    {
                        deck.changed = true;
                    }
                }
                return;
            }
            if (ui != null)
            {
                foreach (UIEquipDeckCardList deck in SceneObjects.All<UIEquipDeckCardList>())
                {
                    deck.changed = true;
                    marked = true;
                }
                foreach (UIEquipPageInventoryPanel pages in SceneObjects.All<UIEquipPageInventoryPanel>())
                {
                    pages.isSaveCheck = true;
                    marked = true;
                }
            }
            if (!marked)
            {
                Singleton<SaveManager>.Instance.SavePlayData(1, false);
            }
        }

        private static bool GachaPlaying()
        {
            return InputActions.GachaPlaying();
        }

        private static void SaveAndRefresh(UnitDataModel unit, bool deckEdit = false)
        {
            MarkUnsaved(deckEdit);
            UI.UIController ui = UI.UIController.Instance;
            if (ui == null)
            {
                return;
            }
            // Best effort: the open screen shows the change, as after the matching button press.
            try
            {
                if (ui.CurrentUIPhase == UIPhase.Main_ItemList && ui.GetUIPanel(UIPanelType.ItemList) is UIEquipPageInventoryPanel items)
                {
                    items.ChangeEquipBook();
                }
                foreach (UISettingEquipPageInvenPanel settingItems in SceneObjects.All<UISettingEquipPageInvenPanel>())
                {
                    if (settingItems.isActiveAndEnabled)
                    {
                        settingItems.ChangeEquipBook(unit);
                    }
                }
                foreach (UIInvenCardListScroll cards in SceneObjects.All<UIInvenCardListScroll>())
                {
                    if (cards.isActiveAndEnabled)
                    {
                        cards.RefreshCardSlotsByInven();
                    }
                }
                foreach (UILibrarianEquipDeckPanel deck in SceneObjects.All<UILibrarianEquipDeckPanel>())
                {
                    if (deck.isActiveAndEnabled)
                    {
                        deck.RefreshAll();
                    }
                }
                if (ui.CurrentUIPhase == UIPhase.BattleSetting && ui.GetUIPanel(UIPanelType.BattleSetting) is UIBattleSettingPanel setting)
                {
                    setting.InfoRightPanel.RefreshEquipedCards();
                    // Not after a deck edit: UpdateEditPanel rebuilds the combat page tab (UISettingCardInvenPanel.SetData),
                    // which scrolls the page list back to the top and re-inits the deck panel, cutting off its floating
                    // copy. A player's click only redraws (UIEquipDeckCardList.InsertCardSlot: RefreshCardSlotsByInven and
                    // the deck panel's RefreshAll), as the loops above already do.
                    if (!deckEdit)
                    {
                        setting.UpdateEditPanel();
                    }
                }
            }
            catch (Exception e)
            {
                // The change itself is saved; only the redraw failed.
                UnityEngine.Debug.LogWarning(Initializer.LogPrefix + "Screen refresh after a library edit failed: " + e.Message);
            }
        }

        private static void ReloadModel(UnitDataModel unit)
        {
            // The librarian's on-screen model shows the key page's appearance.
            UICharacterRenderer renderer = SceneObjects.Singleton<UICharacterRenderer>();
            if (renderer != null)
            {
                renderer.ReloadCharacter(unit);
            }
        }

        private static string Explain(CardEquipState state)
        {
            switch (state)
            {
                case CardEquipState.OverCardLimit:
                    return "the floor already uses the maximum copies of this page";
                case CardEquipState.FarTypeLimit:
                    return "this key page is melee-only and the page is ranged";
                case CardEquipState.NearTypeLimit:
                    return "this key page is ranged-only and the page is melee";
                case CardEquipState.OnlyPageLimit:
                    return "this page can only be used with its own key page";
                default:
                    return "the game refused (" + state + "; the deck may be fixed or locked)";
            }
        }

        // get_inventory's own search (not the game's, which is unreliable outside Korean text): case, accents and
        // apostrophe style don't matter, so "jiao tu" finds "Jiāo Tú" and "Lulu's" finds "Lulu’s".
        private static bool Matches(string name, string search)
        {
            return string.IsNullOrEmpty(search) || Fold(name).IndexOf(Fold(search), StringComparison.Ordinal) >= 0;
        }

        private static string Fold(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in (s ?? "").Normalize(System.Text.NormalizationForm.FormD))
            {
                if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }
                sb.Append(c == '\u2019' || c == '\u2018' ? '\'' : char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        private static SortedDictionary<LorId, (DiceCardXmlInfo, int)> CountCards(List<DiceCardXmlInfo> cards)
        {
            var counts = new SortedDictionary<LorId, (DiceCardXmlInfo, int)>(Comparer<LorId>.Create((a, b) => string.CompareOrdinal(a.ToString(), b.ToString())));
            foreach (DiceCardXmlInfo c in cards)
            {
                counts[c.id] = counts.TryGetValue(c.id, out (DiceCardXmlInfo xml, int n) v) ? (c, v.n + 1) : (c, 1);
            }
            return counts;
        }

        private static JsonObject KeyPageBrief(BookModel b)
        {
            var j = new JsonObject
            {
                { "instance_id", KeyPageId(b) },
                { "id", GameAccess.IdText(b.ClassInfo.id) },
                { "name", b.GetName() },
                { "rarity", b.ClassInfo.Rarity.ToString() },
                { "hp", b.HP },
                { "stagger", b.Break },
                { "range", b.ClassInfo.RangeType.ToString() },
            };
            string blocked = EnsembleBlockedBy(b);
            if (blocked != null)
            {
                j["blocked_by_floor"] = blocked;
            }
            return j;
        }

        /// <summary>
        /// During the Reverberation Ensemble, the floor whose emblem covers this page in the key page list: a page
        /// that floor's won battle uses (worn, or lending its passives). The game ignores clicks on such a card
        /// (UIInvenEquipPageSlot.isBlock), so none of its buttons can be pressed. Null when it isn't blocked.
        /// </summary>
        public static string EnsembleBlockedBy(BookModel book)
        {
            if (LibraryModel.Instance.PlayHistory.Start_TheBlueReverberationPrimaryBattle != 1)
            {
                return null;
            }
            SephirahType floor = book.IsCanUsingEquipPageWhenBlueReverberation();
            return floor == SephirahType.None ? null : floor.ToString();
        }

        /// <summary>Refuses a key page whose card in the list can't be clicked (see EnsembleBlockedBy).</summary>
        public static void RequireListSlotClickable(BookModel book)
        {
            string blocked = EnsembleBlockedBy(book);
            if (blocked != null)
            {
                throw new ToolException("This key page's card in the list shows the " + blocked + " floor's emblem and "
                    + "doesn't respond to clicks. Nothing changed.");
            }
        }

        private static JsonObject KeyPageFull(BookModel b)
        {
            JsonObject j = KeyPageBrief(b);
            j["speed"] = b.SpeedMin + "-" + b.SpeedMax;
            j["speed_dice"] = b.SpeedDiceNum;
            j["light_start"] = b.GetStartPlayPoint();
            j["light_max"] = b.GetMaxPlayPoint();
            var resist = new JsonObject();
            foreach (BehaviourDetail d in new[] { BehaviourDetail.Slash, BehaviourDetail.Penetrate, BehaviourDetail.Hit })
            {
                resist[d.ToString().ToLowerInvariant()] = new JsonObject { { "hp", b.GetResistHP(d).ToString() }, { "stagger", b.GetResistBP(d).ToString() } };
            }
            j["resistances"] = resist;
            var passives = new List<object>();
            foreach (PassiveModel m in b.GetPassiveModelList())
            {
                // Same passives as BookModel.GetPassiveInfoList: the applied (origin) ones, without empty slots.
                if (m.originData.currentpassive == null || m.originData.currentpassive.id == 9999999)
                {
                    continue;
                }
                BookPassiveInfo p = PassiveAttribution.Info(m.originData.currentpassive);
                // The cost is what the Passive Attribution editor shows next to each passive.
                var pj = new JsonObject { { "name", StateReader.Clean(p.name) }, { "desc", StateReader.Clean(p.desc) }, { "cost", p.passive.cost } };
                if (m.originData.receivepassivebookId != m.BookInstanceId && m.originData.receivepassivebookId != -1)
                {
                    BookModel from = LinkedKeyPage(m.originData.receivepassivebookId, b);
                    pj["received_from"] = from != null ? from.GetName() + " (" + KeyPageId(from) + ")" : "?";
                }
                if (m.originData.givePassiveBookId != m.BookInstanceId && m.originData.givePassiveBookId != -1)
                {
                    BookModel to = LinkedKeyPage(m.originData.givePassiveBookId, b);
                    pj["given_to"] = to != null ? to.GetName() + " (" + KeyPageId(to) + ")" : "?";
                }
                passives.Add(pj);
            }
            j["passives"] = passives;
            return j;
        }

        private static LibraryFloorModel RequireFloor(string floorName)
        {
            if (!Enum.TryParse(floorName, true, out SephirahType sep))
            {
                throw new ToolException("Unknown floor '" + floorName + "'. Use the floor names from get_library (e.g. Malkuth, Yesod, Hod).");
            }
            LibraryFloorModel floor = LibraryModel.Instance.GetFloor(sep);
            if (floor == null || !LibraryModel.Instance.IsOpenedSephirah(sep))
            {
                throw new ToolException("The " + sep + " floor isn't open yet.");
            }
            return floor;
        }

        private static UnitDataModel RequireUnit(string floorName, int slot, out LibraryFloorModel floor)
        {
            floor = RequireFloor(floorName);
            List<UnitDataModel> units = floor.GetUnitDataList();
            if (slot < 0 || slot >= units.Count || slot >= floor.GetOpendUnitCount())
            {
                throw new ToolException("The " + floor.Sephirah + " floor has librarian slots 0.." + (Math.Min(units.Count, floor.GetOpendUnitCount()) - 1) + ".");
            }
            UnitDataModel standIn = slot == 0 ? PatronStandIn(floor) : null;
            return standIn ?? units[slot];
        }

        /// <summary>
        /// The unit a battle stage puts in place of a floor's patron librarian: Keter's Realization fields a
        /// temporary Angela instead of the floor's own patron (StageLibraryFloorModel.InitUnitList_KeterFinalFloor).
        /// Reception setup and the battle show her where the patron would be, so slot 0 means her while that stage
        /// is set up. Null when the patron takes part as usual or no stage is being set up.
        /// </summary>
        internal static UnitDataModel PatronStandIn(LibraryFloorModel floor)
        {
            if (UI.UIController.Instance == null || UI.UIController.Instance.CurrentUIPhase != UIPhase.BattleSetting)
            {
                return null;
            }
            StageLibraryFloorModel shown = Singleton<StageController>.Instance.GetCurrentStageFloorModel();
            List<UnitDataModel> units = floor.GetUnitDataList();
            if (shown == null || shown.Sephirah != floor.Sephirah || units.Count == 0
                || shown.GetUnitBattleDataList().Exists(d => d.unitData == units[0]))
            {
                return null;
            }
            return shown.GetUnitBattleDataList().Find(d => d.unitData != null && d.unitData.isSephirah && !units.Contains(d.unitData))?.unitData;
        }

        /// <summary>
        /// get_librarian reads what clicking a librarian in the screen's librarian list shows, so it takes only the
        /// librarians that list offers. Outside reception setup the list is the selected floor's
        /// (UILibrarianCharacterListPanel.SetLibrarianCharacterListPanel_Default), and a locked librarian is faded
        /// and can't be clicked (UICharacterSlot.SetLockSlot). In reception setup it is the librarians of the floor the
        /// setup is showing (SetLibrarianCharacterListPanel_Battle). Without this, any librarian on any floor could
        /// be read from one screen.
        /// </summary>
        private static void RequireListedOnScreen(UnitDataModel unit, LibraryFloorModel floor)
        {
            UI.UIController ui = UI.UIController.Instance;
            if (ui.CurrentUIPhase == UIPhase.BattleSetting)
            {
                StageLibraryFloorModel shown = Singleton<StageController>.Instance.GetCurrentStageFloorModel();
                if (shown == null || !shown.GetUnitBattleDataList().Exists(d => d.unitData == unit))
                {
                    throw new ToolException("Reception setup lists only the librarians of the floor it is showing"
                        + (shown != null ? " (" + shown.Sephirah + ")" : "") + ". Nothing else is shown here.");
                }
                return;
            }
            if (floor.Sephirah != ui.CurrentSephirah)
            {
                throw new ToolException("This screen lists the " + ui.CurrentSephirah + " floor's librarians, not "
                    + floor.Sephirah + "'s. Select that floor first.");
            }
            bool bluePrimary = LibraryModel.Instance.PlayHistory.Start_TheBlueReverberationPrimaryBattle == 1;
            if (unit.IsLockUnit() || (bluePrimary && unit.isLockUnitForBluePrimary()))
            {
                throw new ToolException(unit.name + " is locked on this screen (faded, can't be selected), so the game "
                    + "shows no details for them.");
            }
        }

        private static BookModel RequireKeyPage(int instanceId)
        {
            return KeyPageById(instanceId)
                ?? throw new ToolException("No key page with instance_id " + instanceId + ". See get_librarian or get_inventory kind=key_pages.");
        }

        /// <summary>
        /// The id the tools use for a key page: the game's instanceId, except for the librarians' default key pages,
        /// which all have instanceId 0 (the game tells them apart by context). Those get a negative id from their
        /// librarian's floor and slot, -(1 + floor * 10 + slot), so every key page has its own.
        /// </summary>
        public static int KeyPageId(BookModel book)
        {
            if (book == null || book.instanceId != 0)
            {
                return book?.instanceId ?? 0;
            }
            foreach (LibraryFloorModel floor in LibraryModel.Instance.GetOpenedFloorList())
            {
                List<UnitDataModel> units = floor.GetUnitDataList();
                for (int slot = 0; slot < units.Count; slot++)
                {
                    if (units[slot].defaultBook == book)
                    {
                        return -(1 + (int)floor.Sephirah * 10 + slot);
                    }
                }
            }
            return 0;
        }

        /// <summary>The key page with this tool id (see KeyPageId) among the ones a player can see, or null.</summary>
        public static BookModel KeyPageById(int id)
        {
            return VisibleKeyPages().Find(b => KeyPageId(b) == id);
        }

        /// <summary>
        /// The key pages a player can see: the key page list (BookInventoryModel.GetBookList_equip) and the pages the
        /// librarians wear (their default pages, and The Black Silence's once the game puts it on Roland).
        /// GetBookListAll would also hand out every default page and the hidden Black Silence book, which the game
        /// keeps for Roland after Olivier and never lists.
        /// </summary>
        public static List<BookModel> VisibleKeyPages()
        {
            List<BookModel> pages = Singleton<BookInventoryModel>.Instance.GetBookList_equip();
            foreach (LibraryFloorModel floor in LibraryModel.Instance.GetOpenedFloorList())
            {
                foreach (UnitDataModel unit in floor.GetUnitDataList())
                {
                    if (unit.bookItem != null && !pages.Contains(unit.bookItem))
                    {
                        pages.Add(unit.bookItem);
                    }
                }
            }
            return pages;
        }

        /// <summary>
        /// Who wears a key page. A default key page has no owner set (BookModel.owner), so its wearer is the
        /// librarian whose bookItem it is.
        /// </summary>
        public static UnitDataModel KeyPageWearer(BookModel book)
        {
            if (book.owner != null)
            {
                return book.owner;
            }
            foreach (LibraryFloorModel floor in LibraryModel.Instance.GetOpenedFloorList())
            {
                foreach (UnitDataModel unit in floor.GetUnitDataList())
                {
                    if (unit.bookItem == book)
                    {
                        return unit;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// The key page an attribution link points at. Links to a default key page hold instanceId 0, so those are
        /// found as the game finds them (BookInventoryModel.GetBookByInstanceIdInAllBookEquiped): the default page
        /// that lists this page among its donors, or that this page lists.
        /// </summary>
        private static BookModel LinkedKeyPage(int linkedInstanceId, BookModel from)
        {
            BookInventoryModel inventory = Singleton<BookInventoryModel>.Instance;
            if (linkedInstanceId != 0)
            {
                return inventory.GetBookListAll().Find(b => b.instanceId == linkedInstanceId);
            }
            return inventory.GetBookByInstanceIdInAllBookEquiped(0, from.instanceId, true)
                ?? inventory.GetBookListAll().Find(b => b.instanceId == 0 && b.originData.equipedPassiveBookInstanceId == from.instanceId && b != from);
        }

        public static LorId ParseId(string text)
        {
            // Vanilla ids are plain integers; LorId.ToString() may add a package prefix for mod content.
            string s = text.Trim();
            int colon = s.LastIndexOf(':');
            string pid = colon >= 0 ? s.Substring(0, colon) : "";
            string num = colon >= 0 ? s.Substring(colon + 1) : s;
            if (!int.TryParse(num, out int id))
            {
                throw new ToolException("'" + text + "' is not an id.");
            }
            return string.IsNullOrEmpty(pid) ? new LorId(id) : new LorId(pid, id);
        }
    }
}

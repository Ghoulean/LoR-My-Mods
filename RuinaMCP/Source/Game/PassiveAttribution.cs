using System;
using System.Collections.Generic;
using HarmonyLib;
using RuinaMCP.Mcp;
using UI;
using UnityEngine.EventSystems;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The Passive Attribution window (UIPassiveSuccessionPopup). Changes made in it are reserved until Apply
    /// (BookModel.reservedData); the tools act through the window's own slots and buttons, so the game's checks
    /// (cost budget, unique and locked passives, the four-book limit) apply as they do to clicks.
    /// </summary>
    internal static class PassiveAttribution
    {
        // The passive id the game puts in an attribution slot that holds nothing (UIPassiveSuccessionPopup.ChangePassive).
        private const int EmptySlotPassive = 9999999;

        private static readonly AccessTools.FieldRef<UIPassiveSuccessionPopup, UIPassiveSuccessionList> TargetSlots =
            AccessTools.FieldRefAccess<UIPassiveSuccessionPopup, UIPassiveSuccessionList>("equipPassiveList");

        private static readonly AccessTools.FieldRef<UIPassiveSuccessionBookListPanel, List<BookModel>> Candidates =
            AccessTools.FieldRefAccess<UIPassiveSuccessionBookListPanel, List<BookModel>>("_currentBookList");

        private static readonly AccessTools.FieldRef<UIPassiveSuccessionCenterEquipBookSlot, List<UIPassiveSuccessionCenterPassiveSlot>> DonorPassiveSlots =
            AccessTools.FieldRefAccess<UIPassiveSuccessionCenterEquipBookSlot, List<UIPassiveSuccessionCenterPassiveSlot>>("passiveSlotList");

        public static UIPassiveSuccessionPopup OpenWindow()
        {
            UIPassiveSuccessionPopup popup = UIPassiveSuccessionPopup.Instance;
            return popup != null && popup.IsOpened() && popup.CurrentBookModel != null ? popup : null;
        }

        private static UIPassiveSuccessionPopup RequireWindow()
        {
            UIPassiveSuccessionPopup popup = OpenWindow() ?? throw new ToolException("The Passive Attribution window isn't open. open_passive_attribution opens it (from a librarian's Combat Pages or Key Page tab, or for any key page on the key page screen).");
            if (Flow.PopupOpen())
            {
                throw new ToolException("A popup is open; answer it first.");
            }
            return popup;
        }

        /// <summary>The Attribute Passives button of a key page in the key page screen's list (UIInvenEquipPageSlot.OnClickPassiveSuccessionButton).</summary>
        /// <summary>
        /// The librarian screen's own way in: its right panel's passive list (UILibrarianInfoInCardPhase.
        /// OnPointerClickPassiveSlot), for the open librarian's equipped key page, on the Combat Pages or Key Page tab.
        /// </summary>
        public static JsonObject OpenForOpenLibrarian()
        {
            if (Flow.PopupOpen() || OpenWindow() != null)
            {
                throw new ToolException("Close the open popup or window first.");
            }
            UI.UILibrarianInfoInCardPhase panel = null;
            foreach (UI.UILibrarianInfoInCardPhase p in SceneObjects.All<UI.UILibrarianInfoInCardPhase>())
            {
                if (p.isActiveAndEnabled)
                {
                    panel = p;
                    break;
                }
            }
            UnitDataModel unit = panel != null ? PanelUnit(panel) : null;
            if (unit == null)
            {
                throw new ToolException("Open a librarian's Combat Pages or Key Page tab first (the panel on the right opens Passive Attribution), "
                    + "or give instance_id on the key page screen.");
            }
            if (PanelAttributionDisabled(panel))
            {
                throw new ToolException("The Passive Attribution panel is disabled for " + unit.name + " now"
                    + (LibraryModel.Instance.CanPassiveSuccession() ? "." : ": passive attribution isn't unlocked yet."));
            }
            if (unit.bookItem == null)
            {
                throw new ToolException(unit.name + " has no key page.");
            }
            panel.OnPointerClickPassiveSlot(new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left });
            if (OpenWindow() == null)
            {
                throw new ToolException("The game didn't open the Passive Attribution window for " + unit.name + " (it refuses during The Blue Reverberation's first battle).");
            }
            return Read();
        }

        private static readonly AccessTools.FieldRef<UI.UILibrarianInfoInCardPhase, UnitDataModel> PanelUnit =
            AccessTools.FieldRefAccess<UI.UILibrarianInfoInCardPhase, UnitDataModel>("unitdata");

        private static readonly AccessTools.FieldRef<UI.UILibrarianInfoInCardPhase, bool> PanelAttributionDisabled =
            AccessTools.FieldRefAccess<UI.UILibrarianInfoInCardPhase, bool>("isDisabledPassiveSuccession");

        public static JsonObject Open(int instanceId)
        {
            Library.RequireKeyPageEditor();
            if (Flow.PopupOpen() || OpenWindow() != null)
            {
                throw new ToolException("Close the open popup or window first.");
            }
            BookModel book = Library.RequireKeyPageById(instanceId);
            Library.RequireListSlotClickable(book);
            if (!LibraryModel.Instance.CanPassiveSuccession())
            {
                throw new ToolException("The Attribute Passives button is disabled: passive attribution isn't unlocked yet.");
            }
            if (!book.CanEquipBookByGivePassive())
            {
                throw new ToolException("The Attribute Passives button is disabled for this key page: its passives were given to another key page.");
            }
            if (UI.UIController.Instance.GetUIPanel(UIPanelType.ItemList) is UIEquipPageInventoryPanel items)
            {
                items.HidePreviewPanel();
            }
            UIPassiveSuccessionPopup.Instance.SetDataOnly(book, null);
            return Read();
        }

        /// <summary>The Release Passives button of a key page in the key page screen's list (UIInvenEquipPageSlot.OnClickRelaseButton).</summary>
        /// <summary>
        /// release_key_page_passives as steps for MainThread.Poll, as a player does it: the key page list scrolls to
        /// the page if it isn't on screen (then a pause), the page is clicked to show its buttons (then a pause), the
        /// release button is pressed, and the list gets ClickHoldMs to show the change. A refused press is refused
        /// before any of that.
        /// </summary>
        public static Func<Step<JsonObject>> ReleaseAllSteps(int instanceId)
        {
            return UiAnimation.Steps(done => ReleaseAllRun(instanceId, done));
        }

        private static IEnumerator<int> ReleaseAllRun(int instanceId, Action<JsonObject> done)
        {
            BookModel book = CheckRelease(instanceId);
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
            done(ReleaseAll(instanceId));
            yield return ClickHoldMs;
        }

        private static BookModel CheckRelease(int instanceId)
        {
            Library.RequireKeyPageEditor();
            BookModel book = Library.RequireKeyPageById(instanceId);
            Library.RequireListSlotClickable(book);
            if (book.CanToGivePassiveBook(true))
            {
                throw new ToolException("This key page neither received nor gave passives (the game disables the button).");
            }
            return book;
        }

        public static JsonObject ReleaseAll(int instanceId)
        {
            BookModel book = CheckRelease(instanceId);
            bool received = book.CanEquipBookByGivePassive();
            if (received)
            {
                book.ReleaseAllEquipedPassiveBooks(true);
            }
            else
            {
                BookModel receiver = Singleton<BookInventoryModel>.Instance.GetBookByInstanceIdInAllBookEquiped(book.originData.equipedPassiveBookInstanceId, book.instanceId, true)
                    ?? throw new ToolException("The game can't find the key page these passives went to. Nothing changed.");
                receiver.UnEquipGivePassiveBook(book, true);
            }
            Library.SaveAndRefreshKeyPages();
            return new JsonObject { { "ok", true }, { "key_page", book.GetName() }, { "released", received ? "passives it received" : "passives it gave" } };
        }

        public static JsonObject Read()
        {
            UIPassiveSuccessionPopup popup = OpenWindow() ?? throw new ToolException("The Passive Attribution window isn't open.");
            BookModel target = popup.CurrentBookModel;
            var slots = new List<object>();
            List<UIPassiveSuccessionSlot> slotList = TargetSlots(popup).slotlist;
            for (int i = 0; i < slotList.Count; i++)
            {
                UIPassiveSuccessionSlot slot = slotList[i];
                if (slot == null || !slot.gameObject.activeSelf || slot.isEmpty || slot.passivemodel == null)
                {
                    continue;
                }
                PassiveModel p = slot.passivemodel;
                var j = new JsonObject { { "slot", i + 1 } };
                if (p.reservedData.currentpassive.id == EmptySlotPassive)
                {
                    j["empty"] = true;
                }
                else
                {
                    AddPassive(j, p.reservedData.currentpassive);
                    if (p.IsReceivedSuccessionPassive)
                    {
                        BookModel from = Singleton<BookInventoryModel>.Instance.GetBookByInstanceId(p.reservedData.receivepassivebookId);
                        j["received_from"] = from != null ? from.GetName() : "?";
                    }
                }
                if (slot.isLock || slot.isBlock)
                {
                    j["locked"] = true;
                }
                slots.Add(j);
            }
            var donors = new List<object>();
            foreach (BookModel donor in target.GetEquipedBookList(false))
            {
                var passives = new List<object>();
                foreach (UIPassiveSuccessionCenterPassiveSlot ps in DonorSlots(popup, donor))
                {
                    var j = new JsonObject();
                    AddPassive(j, ps.Passivemodel.originpassive);
                    target.CanSuccessionPassive(ps.Passivemodel, out GivePassiveState state);
                    j["state"] = state == GivePassiveState.None ? "available" : state.ToString().ToLowerInvariant();
                    passives.Add(j);
                }
                donors.Add(new JsonObject { { "instance_id", Library.KeyPageId(donor) }, { "name", donor.GetName() }, { "passives", passives } });
            }
            var candidates = new List<object>();
            List<BookModel> shown = Candidates(popup.rightBookListPanel);
            List<BookModel> equipped = target.GetEquipedBookList(false);
            foreach (BookModel book in shown ?? new List<BookModel>())
            {
                var j = new JsonObject { { "instance_id", Library.KeyPageId(book) }, { "name", book.GetName() } };
                if (!book.CanToGivePassiveBook(false))
                {
                    j["state"] = equipped.Contains(book) ? "added" : "added_to_another_key_page";
                }
                if (BlockedByBlueReverberation(book))
                {
                    j["disabled"] = true;
                }
                candidates.Add(j);
            }
            return new JsonObject
            {
                { "key_page", new JsonObject { { "instance_id", Library.KeyPageId(target) }, { "name", target.GetName() } } },
                { "cost", target.GetCurrentPassiveCost(false) + "/" + target.GetMaxPassiveCost() },
                { "slots", slots },
                { "donor_books", donors },
                { "donor_books_max", 4 },
                { "books", candidates },
                { "note", "Changes are kept only after attribution_close with apply=true." },
            };
        }

        private static void AddPassive(JsonObject j, PassiveXmlInfo p)
        {
            BookPassiveInfo info = Info(p);
            j["passive_id"] = GameAccess.IdText(p.id);
            j["name"] = StateReader.Clean(info.name);
            j["cost"] = info.passive.cost;
            j["desc"] = StateReader.Clean(info.desc);
        }

        /// <summary>
        /// The passive as the game displays it: vanilla passives keep their name and description in
        /// PassiveDescXmlList, not in PassiveXmlInfo (BookPassiveInfo.name/desc).
        /// </summary>
        public static BookPassiveInfo Info(PassiveXmlInfo p)
        {
            return new BookPassiveInfo { passive = Singleton<PassiveXmlList>.Instance.GetData(p.id) ?? p };
        }

        private static bool BlockedByBlueReverberation(BookModel book)
        {
            // UIPassiveSuccessionBookSlot.SetDisabledByTheBluePrimary.
            return LibraryModel.Instance.PlayHistory.Start_TheBlueReverberationPrimaryBattle == 1
                && book.IsCanUsingEquipPageWhenBlueReverberation() != SephirahType.None;
        }

        private static List<UIPassiveSuccessionCenterPassiveSlot> DonorSlots(UIPassiveSuccessionPopup popup, BookModel donor)
        {
            var list = new List<UIPassiveSuccessionCenterPassiveSlot>();
            UIPassiveSuccessionCenterEquipBookSlot bookSlot = popup.centerBookListPanel.GetBookSlot(donor);
            if (bookSlot == null)
            {
                return list;
            }
            foreach (UIPassiveSuccessionCenterPassiveSlot ps in DonorPassiveSlots(bookSlot))
            {
                if (ps != null && ps.gameObject.activeSelf && ps.Passivemodel != null)
                {
                    list.Add(ps);
                }
            }
            return list;
        }

        /// <summary>
        /// attribution_toggle_book as steps for MainThread.Poll: the window's book list scrolls to the book if it
        /// isn't on screen (then a pause), the book is clicked, and the screen gets a pause to show it. A click the
        /// game would refuse is refused before any of that.
        /// </summary>
        public static Func<Step<JsonObject>> ToggleBookSteps(int instanceId)
        {
            return UiAnimation.Steps(done => ToggleBookRun(instanceId, done));
        }

        private static IEnumerator<int> ToggleBookRun(int instanceId, Action<JsonObject> done)
        {
            UIPassiveSuccessionPopup popup = RequireWindow();
            BookModel target = popup.CurrentBookModel;
            BookModel book = RequireCandidate(popup, instanceId);
            if (BlockedByBlueReverberation(book))
            {
                throw new ToolException("This key page is disabled in the list.");
            }
            if (book.CanToGivePassiveBook(false) && target.GetEquipedBookList(false).Count >= MaxDonors)
            {
                throw new ToolException("The game refused: a key page takes at most " + MaxDonors + " donor books.");
            }
            IEnumerator<int> show = ShowBook(popup, book);
            while (show.MoveNext())
            {
                yield return show.Current;
            }
            done(ToggleBook(instanceId));
            yield return ClickHoldMs;
        }

        /// <summary>
        /// attribution_toggle_passive as steps for MainThread.Poll. From a donor already added, the passive is
        /// clicked, then a pause. From a key page in the book list that isn't a donor yet, as a player would: the
        /// list scrolls to it (then a pause), it's added as a donor (then a pause), and its passive is clicked (then
        /// a pause). Everything the game would refuse is checked before anything is shown; if the passive is still
        /// refused, the book added for it is taken back.
        /// </summary>
        public static Func<Step<JsonObject>> TogglePassiveSteps(int donorInstanceId, string passiveId)
        {
            return UiAnimation.Steps(done => TogglePassiveRun(donorInstanceId, passiveId, done));
        }

        private static IEnumerator<int> TogglePassiveRun(int donorInstanceId, string passiveId, Action<JsonObject> done)
        {
            UIPassiveSuccessionPopup popup = RequireWindow();
            BookModel target = popup.CurrentBookModel;
            if (target.GetEquipedBookList(false).Exists(b => Library.KeyPageId(b) == donorInstanceId))
            {
                done(TogglePassive(donorInstanceId, passiveId));
                yield return ClickHoldMs;
                yield break;
            }
            BookModel book = (Candidates(popup.rightBookListPanel) ?? new List<BookModel>()).Find(b => Library.KeyPageId(b) == donorInstanceId)
                ?? throw new ToolException("Key page " + donorInstanceId + " isn't one of this window's donor books, and its book list shows no key page with that instance_id. See get_passive_attribution.");
            if (BlockedByBlueReverberation(book))
            {
                throw new ToolException("This key page is disabled in the list.");
            }
            if (!book.CanToGivePassiveBook(false))
            {
                throw new ToolException("This key page is a donor of another key page. attribution_toggle_book on it asks to take it back from there first.");
            }
            if (target.GetEquipedBookList(false).Count >= MaxDonors)
            {
                throw new ToolException("The game refused: a key page takes at most " + MaxDonors + " donor books.");
            }
            PassiveModel passive = book.GetPassiveModelList().Find(m => m.originpassive != null && GameAccess.IdText(m.originpassive.id) == passiveId)
                ?? throw new ToolException("That key page has no passive " + passiveId + ". See get_passive_attribution.");
            target.CanSuccessionPassive(passive, out GivePassiveState state);
            if (state == GivePassiveState.Unique || state == GivePassiveState.Lock)
            {
                throw new ToolException("This passive is greyed out (" + state.ToString().ToLowerInvariant() + ") and can't be attributed.");
            }
            if (!HasEmptySlot(popup))
            {
                throw new ToolException("The key page has no empty attribution slot. Free one with attribution_remove_passive.");
            }
            int cost = target.GetCurrentPassiveCost(false);
            if (cost + Info(passive.originpassive).passive.cost > target.GetMaxPassiveCost())
            {
                throw new ToolException("The game refused: it would go over the cost budget (" + cost + "/" + target.GetMaxPassiveCost() + "). Nothing changed.");
            }

            IEnumerator<int> show = ShowBook(popup, book);
            while (show.MoveNext())
            {
                yield return show.Current;
            }
            popup = RequireWindow();
            if (!popup.EquipBook(book))
            {
                throw new ToolException("The game refused to add the key page as a donor. Nothing changed.");
            }
            yield return ClickHoldMs;
            JsonObject r;
            try
            {
                r = TogglePassive(donorInstanceId, passiveId);
            }
            catch (ToolException)
            {
                if (OpenWindow() != null)
                {
                    popup.UnEquipBook(book);
                }
                throw;
            }
            r["donor_added"] = book.GetName();
            done(r);
            yield return ClickHoldMs;
        }

        /// <summary>
        /// The hold after each click in the window (a book added or taken back as a donor, a passive picked), so a
        /// watcher sees what changed. Longer than UiAnimation.PauseMs: at that the changes went by too fast.
        /// </summary>
        private const int ClickHoldMs = 250;

        /// <summary>The window's limit on donor books (UIPassiveSuccessionPopup.EquipBook refuses a fifth).</summary>
        private const int MaxDonors = 4;

        private static BookModel RequireCandidate(UIPassiveSuccessionPopup popup, int instanceId)
        {
            return (Candidates(popup.rightBookListPanel) ?? new List<BookModel>()).Find(b => Library.KeyPageId(b) == instanceId)
                ?? throw new ToolException("The window's book list shows no key page with instance_id " + instanceId + ". See get_passive_attribution.");
        }

        private static bool HasEmptySlot(UIPassiveSuccessionPopup popup)
        {
            return TargetSlots(popup).slotlist.Exists(s => s != null && !s.isEmpty && s.passivemodel != null && s.passivemodel.reservedData.currentpassive.id == EmptySlotPassive);
        }

        /// <summary>Scrolls the window's book list to the book if it isn't on screen, then pauses.</summary>
        private static IEnumerator<int> ShowBook(UIPassiveSuccessionPopup popup, BookModel book)
        {
            List<BookModel> listed = Candidates(popup.rightBookListPanel) ?? new List<BookModel>();
            bool scrolled = false;
            IEnumerator<int> scroll = GridScroll.ScrollIntoView(popup.rightBookListPanel, listed.IndexOf(book), listed.Count, s => scrolled = s);
            while (scroll.MoveNext())
            {
                yield return scroll.Current;
            }
            if (scrolled)
            {
                yield return UiAnimation.PauseMs;
            }
        }

        /// <summary>A book in the right-hand list (UIPassiveSuccessionBookSlot.OnPointerClick): adds it as a donor, or removes it.</summary>
        /// <summary>
        /// Ends a donor book's add animation that hasn't finished yet, as it ends by itself: a book added as a donor
        /// (UIPassiveSuccessionCenterPanel.StartEquipedAnimation) turns its slot's Animator on, and the clip turns it
        /// off when it ends. Every click in the window redraws the donor list (SetBooksData), which hides and shows
        /// each slot; an Animator still on restarts its clip when its slot shows again. A player waits long enough
        /// for the clip to end, but the tools click faster, so the last book added replayed its add animation on
        /// every passive toggled after it. This does what StartEquipedAnimation does to the other slots
        /// (SetOffNormalSlotInAnim).
        /// </summary>
        private static void SettleBookAnimations(UIPassiveSuccessionPopup popup)
        {
            List<UIPassiveSuccessionCenterEquipBookSlot> slots = Traverse.Create(popup.centerBookListPanel)
                .Field("equipBookSlotList").GetValue<List<UIPassiveSuccessionCenterEquipBookSlot>>();
            if (slots == null)
            {
                return;
            }
            foreach (UIPassiveSuccessionCenterEquipBookSlot s in slots)
            {
                if (s != null && s.anim != null && s.anim.enabled)
                {
                    s.SetOffNormalSlotInAnim();
                }
            }
        }

        public static JsonObject ToggleBook(int instanceId)
        {
            UIPassiveSuccessionPopup popup = RequireWindow();
            SettleBookAnimations(popup);
            BookModel target = popup.CurrentBookModel;
            BookModel book = (Candidates(popup.rightBookListPanel) ?? new List<BookModel>()).Find(b => Library.KeyPageId(b) == instanceId)
                ?? throw new ToolException("The window's book list shows no key page with instance_id " + instanceId + ". See get_passive_attribution.");
            if (BlockedByBlueReverberation(book))
            {
                throw new ToolException("This key page is disabled in the list.");
            }
            if (!book.CanToGivePassiveBook(false))
            {
                if (target.GetEquipedBookList(false).Contains(book))
                {
                    popup.UnEquipBook(book);
                    return Result("removed", book);
                }
                UIAlarmPopup.instance.SetAlarmText(UIAlarmType.PassiveSuccessionReleaseOtherEquipedbook, UIAlarmButtonType.YesNo, delegate (bool yes)
                {
                    if (yes)
                    {
                        popup.UnEquipBookOtherBook(book);
                    }
                }, "", "");
                return new JsonObject
                {
                    { "book", book.GetName() },
                    { "next", "This book is added to another key page. The game asks in a popup whether to take it back from there (answer_popup yes); then call this again to add it here." },
                };
            }
            if (!popup.EquipBook(book))
            {
                throw new ToolException("The game refused: a key page takes at most 4 donor books.");
            }
            return Result("added", book);
        }

        /// <summary>A donor's passive in the center panel (UIPassiveSuccessionCenterPassiveSlot.OnPointerClick): attributes it, or takes it back.</summary>
        public static JsonObject TogglePassive(int donorInstanceId, string passiveId)
        {
            UIPassiveSuccessionPopup popup = RequireWindow();
            BookModel target = popup.CurrentBookModel;
            BookModel donor = target.GetEquipedBookList(false).Find(b => Library.KeyPageId(b) == donorInstanceId)
                ?? throw new ToolException("Key page " + donorInstanceId + " isn't one of this window's donor books. Add it with attribution_toggle_book.");
            UIPassiveSuccessionCenterPassiveSlot slot = DonorSlots(popup, donor).Find(ps => GameAccess.IdText(ps.Passivemodel.originpassive.id) == passiveId)
                ?? throw new ToolException("That donor shows no passive " + passiveId + ". See get_passive_attribution.");
            target.CanSuccessionPassive(slot.Passivemodel, out GivePassiveState state);
            if (state == GivePassiveState.Unique || state == GivePassiveState.Lock)
            {
                throw new ToolException("This passive is greyed out (" + state.ToString().ToLowerInvariant() + ") and can't be attributed.");
            }
            int costBefore = target.GetCurrentPassiveCost(false);
            bool wasUsing = state == GivePassiveState.Using;
            if (!wasUsing && !TargetSlots(popup).slotlist.Exists(s => s != null && !s.isEmpty && s.passivemodel != null && s.passivemodel.reservedData.currentpassive.id == EmptySlotPassive))
            {
                throw new ToolException("The key page has no empty attribution slot. Free one with attribution_remove_passive.");
            }
            SettleBookAnimations(popup);
            slot.OnPointerClick(null);
            target.CanSuccessionPassive(slot.Passivemodel, out GivePassiveState after);
            if (!wasUsing && after != GivePassiveState.Using)
            {
                throw new ToolException("The game refused: it would go over the cost budget (" + costBefore + "/" + target.GetMaxPassiveCost() + "). Nothing changed.");
            }
            return new JsonObject
            {
                { "ok", true },
                { wasUsing ? "removed" : "attributed", StateReader.Clean(Info(slot.Passivemodel.originpassive).name) },
                { "cost", target.GetCurrentPassiveCost(false) + "/" + target.GetMaxPassiveCost() },
            };
        }

        /// <summary>
        /// attribution_remove_passive as steps for MainThread.Poll: the slot is hovered (UIPassiveSuccessionSlot
        /// shows its release mark) for SlotHoverMs, then clicked, then ClickHoldMs to show the emptied slot.
        /// </summary>
        public static Func<Step<JsonObject>> RemovePassiveSteps(int slotNumber)
        {
            return UiAnimation.Steps(done => RemovePassiveRun(slotNumber, done));
        }

        /// <summary>Hovering an attributed passive's slot, with its release mark showing, before the click.</summary>
        private const int SlotHoverMs = 100;

        private static IEnumerator<int> RemovePassiveRun(int slotNumber, Action<JsonObject> done)
        {
            UIPassiveSuccessionSlot slot = RequireRemovableSlot(RequireWindow(), slotNumber);
            slot.OnPointerEnter(null);
            yield return SlotHoverMs;
            JsonObject r = RemovePassive(slotNumber);
            if (slot != null)
            {
                slot.OnPointerExit(null);
            }
            done(r);
            yield return ClickHoldMs;
        }

        private static UIPassiveSuccessionSlot RequireRemovableSlot(UIPassiveSuccessionPopup popup, int slotNumber)
        {
            List<UIPassiveSuccessionSlot> slots = TargetSlots(popup).slotlist;
            UIPassiveSuccessionSlot slot = slotNumber >= 1 && slotNumber <= slots.Count ? slots[slotNumber - 1] : null;
            if (slot == null || !slot.gameObject.activeSelf || slot.isEmpty || slot.passivemodel == null)
            {
                throw new ToolException("No slot " + slotNumber + ". See get_passive_attribution.");
            }
            if (!slot.passivemodel.IsReceivedSuccessionPassive || slot.isLock || slot.isBlock)
            {
                throw new ToolException("Slot " + slotNumber + " holds no attributed passive to remove.");
            }
            return slot;
        }

        /// <summary>An attributed passive in the key page's own list (UIPassiveSuccessionSlot.OnPointerClick): takes it back.</summary>
        public static JsonObject RemovePassive(int slotNumber)
        {
            UIPassiveSuccessionPopup popup = RequireWindow();
            UIPassiveSuccessionSlot slot = RequireRemovableSlot(popup, slotNumber);
            SettleBookAnimations(popup);
            string name = StateReader.Clean(Info(slot.passivemodel.reservedData.currentpassive).name);
            slot.OnPointerClick(null);
            return new JsonObject { { "ok", true }, { "removed", name }, { "cost", popup.CurrentBookModel.GetCurrentPassiveCost(false) + "/" + popup.CurrentBookModel.GetMaxPassiveCost() } };
        }

        /// <summary>The window's Apply and Cancel buttons; both ask for confirmation in the game's popup.</summary>
        public static JsonObject Close(bool apply)
        {
            UIPassiveSuccessionPopup popup = RequireWindow();
            if (apply)
            {
                popup.OnClickApplyButton();
            }
            else
            {
                popup.OnClickCancelButton();
            }
            return new JsonObject
            {
                { "next", "The game asks for confirmation in a popup (see 'popup'; answer_popup yes " + (apply ? "keeps the changes" : "discards the changes") + " and closes the window)." },
            };
        }

        private static JsonObject Result(string what, BookModel book)
        {
            return new JsonObject { { "ok", true }, { what, book.GetName() } };
        }
    }
}

using System.Collections.Generic;
using LOR_DiceSystem;
using RuinaMCP.Mcp;
using UI;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The combat page screen's saved deck lists (DeckListModel, 20 slots shared by every librarian): "Save Current
    /// Setup", "Load Combat Page List" and the delete X. The game's buttons confirm in its popup, as these tools do.
    /// </summary>
    internal static class SavedDecks
    {
        private static UnitDataModel RequireEditor()
        {
            UnitDataModel unit = Library.RequireDeckEditor();
            if (Flow.PopupOpen())
            {
                throw new ToolException("A popup is open; answer it first.");
            }
            if (unit.IsChangeItemLock())
            {
                // UILibrarianEquipDeckPanel.SetData disables the deck list buttons for this librarian.
                throw new ToolException("The deck list buttons are disabled for " + unit.name + ": their deck can't be changed now.");
            }
            return unit;
        }

        private static List<DeckSlotModel> Slots()
        {
            return Singleton<DeckListModel>.Instance.DeckListData;
        }

        private static DeckSlotModel RequireSlot(int slot)
        {
            List<DeckSlotModel> slots = Slots();
            if (slot < 0 || slot >= slots.Count)
            {
                throw new ToolException("slot must be 0 to " + (slots.Count - 1) + ".");
            }
            return slots[slot];
        }

        private static bool IsEmpty(DeckSlotModel s)
        {
            return s.Deck == null || s.Deck.IsDeckEmpty();
        }

        public static JsonObject List()
        {
            UnitDataModel unit = Library.RequireDeckEditor();
            var list = new List<object>();
            List<DeckSlotModel> slots = Slots();
            for (int i = 0; i < slots.Count; i++)
            {
                DeckSlotModel s = slots[i];
                var j = new JsonObject { { "slot", i } };
                if (IsEmpty(s))
                {
                    j["empty"] = true;
                    list.Add(j);
                    continue;
                }
                j["name"] = s.Name;
                var pages = new List<object>();
                var counts = new Dictionary<string, JsonObject>();
                foreach (DiceCardXmlInfo card in s.Deck.GetAllCardList())
                {
                    string id = GameAccess.IdText(card.id);
                    if (counts.TryGetValue(id, out JsonObject seen))
                    {
                        seen["count"] = (int)seen["count"] + 1;
                        continue;
                    }
                    var p = new JsonObject { { "id", id }, { "name", StateReader.Clean(card.Name) }, { "count", 1 } };
                    // The preview flags exclusive pages that the open librarian's key page can't use
                    // (UIDeckCardList.SetDeckCheck).
                    if (card.optionList.Contains(CardOption.OnlyPage) && (unit.bookItem == null || !unit.bookItem.GetOnlyCards().Exists(x => x.id == card.id)))
                    {
                        p["doesnt_fit_key_page"] = true;
                    }
                    counts[id] = p;
                    pages.Add(p);
                }
                j["pages"] = pages;
                j["page_count"] = s.Deck.GetAllCardList().Count;
                list.Add(j);
            }
            return new JsonObject { { "librarian", unit.name }, { "saved_decks", list } };
        }

        /// <summary>Save Current Setup, then a slot (UIDeckSlot.OnPointerClick in save mode).</summary>
        public static JsonObject Save(int slot, string name)
        {
            UnitDataModel unit = RequireEditor();
            DeckSlotModel s = RequireSlot(slot);
            if (unit.GetDeck().Count == 0)
            {
                throw new ToolException(unit.name + "'s deck is empty; there's nothing to save.");
            }
            if (IsEmpty(s))
            {
                Overwrite(unit, slot, name);
                return new JsonObject { { "ok", true }, { "slot", slot }, { "name", Slots()[slot].Name } };
            }
            UIAlarmPopup.instance.SetAlarmText(UIAlarmType.DeckSaveAlarm, UIAlarmButtonType.YesNo, delegate (bool yes)
            {
                if (yes)
                {
                    Overwrite(unit, slot, name);
                }
            }, "", "");
            return new JsonObject { { "next", "Slot " + slot + " holds '" + s.Name + "'. The game asks in a popup whether to overwrite it (answer_popup)." } };
        }

        private static void Overwrite(UnitDataModel unit, int slot, string name)
        {
            DeckSlotModel s = Slots()[slot];
            s.Deck = unit.bookItem.CopyCurrentDeck();
            if (!string.IsNullOrEmpty(name))
            {
                s.Name = name;
            }
            Changed();
        }

        /// <summary>Load Combat Page List, then a slot's Apply button (UIDeckInfoPopup.OnclickApplyDeckButton).</summary>
        public static JsonObject Load(int slot)
        {
            UnitDataModel unit = RequireEditor();
            DeckSlotModel s = RequireSlot(slot);
            if (IsEmpty(s))
            {
                throw new ToolException("Slot " + slot + " is empty.");
            }
            UIAlarmPopup.instance.SetAlarmText(UIAlarmType.DeckApplyAlarm, UIAlarmButtonType.YesNo, delegate (bool yes)
            {
                if (!yes)
                {
                    return;
                }
                unit.EmptyDeckToInventory();
                foreach (DiceCardXmlInfo card in s.Deck.GetAllCardList())
                {
                    unit.AddCardFromInventory(card.id);
                }
                Changed();
            }, "", "");
            return new JsonObject
            {
                { "next", "The game asks in a popup whether to replace " + unit.name + "'s deck with '" + s.Name + "' (answer_popup). "
                    + "Pages the inventory or the key page can't supply are left out; read the deck afterwards." },
            };
        }

        /// <summary>The delete X of a saved deck (UIDeckSlot.OnClickDeleteSlotButton, UIDeckList.DeleteSlot).</summary>
        public static JsonObject Delete(int slot)
        {
            RequireEditor();
            DeckSlotModel s = RequireSlot(slot);
            if (IsEmpty(s))
            {
                throw new ToolException("Slot " + slot + " is empty.");
            }
            UIAlarmPopup.instance.SetAlarmText(UIAlarmType.DeckDeleteAlarm, UIAlarmButtonType.YesNo, delegate (bool yes)
            {
                if (!yes)
                {
                    return;
                }
                // The later slots move up and an empty one is added at the end, as in the game.
                List<DeckSlotModel> slots = Slots();
                slots.RemoveAt(slot);
                slots.Add(new DeckSlotModel { Deck = new DeckModel(), Name = "" });
                Singleton<DeckListModel>.Instance.SetDeckListData(slots);
                Changed();
            }, "", "");
            return new JsonObject { { "next", "The game asks in a popup whether to delete '" + s.Name + "' (answer_popup). Later slots move up by one." } };
        }

        private static void Changed()
        {
            foreach (UILibrarianEquipDeckPanel panel in SceneObjects.All<UILibrarianEquipDeckPanel>())
            {
                if (!panel.isActiveAndEnabled)
                {
                    continue;
                }
                // Redraws the deck and any open deck list, as the game's handlers do.
                panel.SetData();
                panel.RefreshAll();
                if (panel.DeckListPanel != null && panel.DeckListPanel.isActiveAndEnabled)
                {
                    if (panel.DeckListPanel.currentPanelState == UIDeckState.Load)
                    {
                        panel.DeckListPanel.SetDeckSelectList();
                    }
                    else
                    {
                        panel.DeckListPanel.SetDeckSaveList();
                    }
                }
            }
            // Saves the deck lists with the rest of the library, and redraws the deck as the other deck tools do.
            Library.SaveAndRefreshKeyPages();
        }
    }
}

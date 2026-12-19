using System;
using System.Collections.Generic;
using GameSave;
using RuinaMCP.Mcp;
using UI;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The Librarian Info tab's battle symbols (gifts): each librarian owns their own, and equips one per slot.
    /// The tools act like the tab's symbol picker (UIGiftInventory.OnClickGiftSlot and OnClickUnequip), so they
    /// work only while that tab shows the librarian.
    /// </summary>
    internal static class BattleSymbols
    {
        /// <summary>The Librarian Info tab, if it's open on the current librarian.</summary>
        public static UILibrarianAppearanceInfoPanel OpenPanel()
        {
            UI.UIController ui = UI.UIController.Instance;
            if (GameAccess.SceneName() != "library" || ui == null || ui.CurrentUnit == null)
            {
                return null;
            }
            UILibrarianAppearanceInfoPanel panel = SceneObjects.First<UILibrarianAppearanceInfoPanel>();
            return panel != null && panel.isActiveAndEnabled && panel.unitData == ui.CurrentUnit ? panel : null;
        }

        private static UILibrarianAppearanceInfoPanel RequirePanel()
        {
            return OpenPanel() ?? throw new ToolException("Open a librarian's Librarian Info tab first. Battle symbols are changed there.");
        }

        /// <summary>The symbols the open librarian owns, equipped ones first, as the tab and its picker show them.</summary>
        public static JsonObject List()
        {
            UnitDataModel unit = RequirePanel().unitData;
            var equipped = new List<object>();
            foreach (GiftModel gift in unit.giftInventory.GetEquippedList())
            {
                JsonObject j = SymbolJson(gift);
                j["shown"] = gift.isShowEquipGift;
                equipped.Add(j);
            }
            var owned = new List<object>();
            foreach (GiftModel gift in unit.giftInventory.GetUnequippedList())
            {
                // Symbols without a slot (GiftPosition.None) aren't offered by the picker, which lists one slot's
                // symbols at a time.
                if (gift.ClassInfo.Position != GiftPosition.None)
                {
                    owned.Add(SymbolJson(gift));
                }
            }
            return new JsonObject
            {
                { "librarian", unit.name },
                { "slots", AllSlotNames() },
                { "equipped", equipped },
                { "unequipped", owned },
            };
        }

        /// <summary>
        /// equip_battle_symbol as steps for MainThread.Poll, played as a player's clicks: the slot's symbol picker
        /// opens (UILibrarianAppearanceInfoPanel.OnClickGift), the picker pages down to the symbol if it isn't in
        /// view (UIGiftInventory.OnScroll, its arrow buttons, spread over UiAnimation.ScrollMs), the symbol is
        /// clicked (UIGiftInventory.OnClickGiftSlot) and the picker closes (OnClickCloseInven), with pauses
        /// between. A symbol that can't be equipped, or is already, fails or returns at once, with no animation.
        /// </summary>
        public static Func<Step<JsonObject>> EquipSteps(int symbolId)
        {
            return UiAnimation.Steps(done => EquipRun(symbolId, done));
        }

        /// <summary>Wait after the picker opens, before it pages or the symbol is clicked.</summary>
        private const int OpenPauseMs = 100;

        private static IEnumerator<int> EquipRun(int symbolId, Action<JsonObject> done)
        {
            UILibrarianAppearanceInfoPanel panel = RequirePanel();
            UnitDataModel unit = panel.unitData;
            GiftModel gift = unit.giftInventory.GetGifts().Find(g => g.GetGiftClassInfoId() == symbolId)
                ?? throw new ToolException("This librarian has no battle symbol " + symbolId + ". See get_battle_symbols.");
            GiftPosition position = gift.ClassInfo.Position;
            if (position == GiftPosition.None || gift.ClassInfo.NoAppear)
            {
                throw new ToolException("The symbol picker doesn't offer this symbol, so it can't be equipped.");
            }
            if (unit.giftInventory.GetEquippedList().Contains(gift))
            {
                done(new JsonObject { { "ok", true }, { "note", "already equipped" } });
                yield break;
            }
            UIGiftPreviewSlot preview = PreviewSlots(panel)[(int)position];
            if (preview == null || preview.isDisabled)
            {
                throw new ToolException("The " + SlotName(position) + " slot isn't available now.");
            }
            GiftModel replaced = unit.giftInventory.GetEquippedList().Find(g => g.ClassInfo.Position == position);
            UIGiftInventory picker = panel.giftInventory;

            // Open the slot's picker. A click on the slot whose picker is already open would close it instead.
            if (picker.isActive && panel.currentGiftPreviewSlot == preview)
            {
                picker.SetGiftData(preview);
            }
            else
            {
                panel.OnClickGift(preview);
            }
            yield return OpenPauseMs;

            // Page down until the symbol is in view, as pressing the down arrow does.
            List<GiftModel> listed = PickerList(picker);
            int index = listed.IndexOf(gift);
            int visible = PickerSlots(picker).Count;
            int presses = index - visible + 1;
            if (presses > 0)
            {
                int perPress = UiAnimation.ScrollMs / presses;
                for (int i = 0; i < presses; i++)
                {
                    if (!Unchanged(panel, unit, picker))
                    {
                        throw new ToolException("The screen changed while the symbol picker was paging. Nothing was equipped.");
                    }
                    picker.OnScroll(2);
                    yield return perPress;
                }
                yield return UiAnimation.PauseMs;
            }

            if (!Unchanged(panel, unit, picker))
            {
                throw new ToolException("The screen changed before the symbol was clicked. Nothing was equipped.");
            }
            UIGiftInvenSlot slot = PickerSlots(picker).Find(x => x != null && x.gameObject.activeInHierarchy && x.giftData == gift);
            if (slot != null)
            {
                // The click on the symbol: equips it, redraws the slot and the librarian, refreshes the picker.
                picker.OnClickGiftSlot(slot);
            }
            else if (unit.giftInventory.Equip(gift))
            {
                panel.OnChangeGift(position);
            }
            if (!unit.giftInventory.GetEquippedList().Contains(gift))
            {
                throw new ToolException("The game refused to equip this symbol. Nothing changed.");
            }
            Singleton<SaveManager>.Instance.SavePlayData(1, false);
            yield return UiAnimation.PauseMs;

            if (picker != null && picker.isActive)
            {
                picker.OnClickCloseInven();
            }
            var result = new JsonObject { { "ok", true }, { "equipped", SymbolJson(gift) } };
            if (replaced != null)
            {
                result["replaced"] = StateReader.Clean(replaced.GetName());
            }
            done(result);
        }

        private static bool Unchanged(UILibrarianAppearanceInfoPanel panel, UnitDataModel unit, UIGiftInventory picker)
        {
            return OpenPanel() == panel && panel.unitData == unit && picker != null && picker.isActive;
        }

        private static readonly HarmonyLib.AccessTools.FieldRef<UIGiftInventory, List<GiftModel>> PickerList =
            HarmonyLib.AccessTools.FieldRefAccess<UIGiftInventory, List<GiftModel>>("giftListData");

        private static readonly HarmonyLib.AccessTools.FieldRef<UIGiftInventory, List<UIGiftInvenSlot>> PickerSlots =
            HarmonyLib.AccessTools.FieldRefAccess<UIGiftInventory, List<UIGiftInvenSlot>>("giftSlotList");

        public static JsonObject Unequip(string slot)
        {
            UILibrarianAppearanceInfoPanel panel = RequirePanel();
            UnitDataModel unit = panel.unitData;
            GiftPosition position = ParseSlot(slot);
            GiftModel gift = unit.giftInventory.GetEquippedList().Find(g => g.ClassInfo.Position == position)
                ?? throw new ToolException("Nothing is equipped in the " + SlotName(position) + " slot.");
            unit.giftInventory.UnEquip(gift);
            AfterChange(panel, unit, position);
            return new JsonObject { { "ok", true }, { "unequipped", StateReader.Clean(gift.GetName()) }, { "slot", SlotName(position) } };
        }

        /// <summary>
        /// The eye toggle on a slot (UIGiftPreviewSlot.OnClickToggle): whether the symbol is drawn on the librarian.
        /// Its effect applies either way.
        /// </summary>
        public static JsonObject Show(string slot, bool shown)
        {
            UILibrarianAppearanceInfoPanel panel = RequirePanel();
            GiftPosition position = ParseSlot(slot);
            GiftModel gift = panel.unitData.giftInventory.GetEquippedList().Find(g => g.ClassInfo.Position == position)
                ?? throw new ToolException("Nothing is equipped in the " + SlotName(position) + " slot, so it has nothing to show or hide.");
            if (gift.isShowEquipGift != shown)
            {
                UIGiftPreviewSlot preview = PreviewSlots(panel)[(int)position];
                if (preview == null || preview.isDisabled)
                {
                    throw new ToolException("The " + SlotName(position) + " slot's eye toggle isn't available now.");
                }
                // The same click the eye takes: flips the flag, marks the tab changed and redraws the librarian.
                preview.OnClickToggle(null);
                Singleton<SaveManager>.Instance.SavePlayData(1, false);
            }
            return new JsonObject { { "ok", true }, { "slot", SlotName(position) }, { "symbol", StateReader.Clean(gift.GetName()) }, { "shown", gift.isShowEquipGift } };
        }

        private static readonly HarmonyLib.AccessTools.FieldRef<UILibrarianAppearanceInfoPanel, List<UIGiftPreviewSlot>> PreviewSlots =
            HarmonyLib.AccessTools.FieldRefAccess<UILibrarianAppearanceInfoPanel, List<UIGiftPreviewSlot>>("giftPreviewSlots");

        private static GiftPosition ParseSlot(string slot)
        {
            GiftPosition position = Slots.Find(p => string.Equals(SlotName(p), slot.Trim(), StringComparison.OrdinalIgnoreCase));
            if (!string.Equals(SlotName(position), slot.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new ToolException("Unknown slot '" + slot + "'. The slots are: " + string.Join(", ", AllSlotNames()) + ".");
            }
            return position;
        }

        private static readonly List<GiftPosition> Slots = new List<GiftPosition>
        {
            GiftPosition.Eye, GiftPosition.Nose, GiftPosition.Cheek, GiftPosition.Mouth, GiftPosition.Ear,
            GiftPosition.HairAccessory, GiftPosition.Hood, GiftPosition.Mask, GiftPosition.Helmet,
        };

        /// <summary>A slot's name as the Librarian Info tab shows it (UIGiftPreviewSlot.SetData), e.g. "Headwear 1".</summary>
        public static string SlotName(GiftPosition position)
        {
            int i = Slots.IndexOf(position);
            if (i < 0)
            {
                return "";
            }
            string[] keys = { "ui_gift_eye", "ui_gift_nose", "ui_gift_cheek", "ui_gift_mouth", "ui_gift_ear", "ui_gift_headdress1", "ui_gift_headdress2", "ui_gift_headdress3", "ui_gift_headdress4" };
            return StateReader.Clean(TextDataModel.GetText(keys[i], Array.Empty<object>()));
        }

        private static List<object> AllSlotNames()
        {
            return Slots.ConvertAll(p => (object)SlotName(p));
        }

        private static void AfterChange(UILibrarianAppearanceInfoPanel panel, UnitDataModel unit, GiftPosition position)
        {
            // OnChangeGift redraws the slot and the librarian's model, and marks the change for the tab's own save on
            // leaving; saving now as well keeps it if the game is closed first.
            panel.OnChangeGift(position);
            Singleton<SaveManager>.Instance.SavePlayData(1, false);
        }

        private static JsonObject SymbolJson(GiftModel gift)
        {
            return new JsonObject
            {
                { "id", gift.GetGiftClassInfoId() },
                { "slot", SlotName(gift.ClassInfo.Position) },
                { "name", StateReader.Clean(gift.GetName()) },
                { "effect", StateReader.Clean(gift.GiftDesc) },
            };
        }
    }
}

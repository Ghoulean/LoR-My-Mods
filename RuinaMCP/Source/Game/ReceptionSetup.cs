using System.Collections.Generic;
using HarmonyLib;
using RuinaMCP.Mcp;
using UI;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The librarian list on the right of the librarian screens, and reception setup's view toggle and edit panel.
    /// Each tool runs the handler the matching click runs.
    /// </summary>
    internal static class ReceptionSetup
    {
        private static readonly AccessTools.FieldRef<UICharacterListPanel, UICharacterList> ListOf =
            AccessTools.FieldRefAccess<UICharacterListPanel, UICharacterList>("CharacterList");

        private static readonly AccessTools.FieldRef<UIBattleSettingPanel, bool> ActsShown =
            AccessTools.FieldRefAccess<UIBattleSettingPanel, bool>("isWaveOn");

        private static readonly UIPhase[] ListPhases = { UIPhase.Sephirah, UIPhase.Librarian, UIPhase.Librarian_CardList, UIPhase.Main_ItemList, UIPhase.BattleSetting };

        public static bool ListShown()
        {
            UI.UIController ui = UI.UIController.Instance;
            return GameAccess.SceneName() == "library" && ui != null && System.Array.IndexOf(ListPhases, ui.CurrentUIPhase) >= 0;
        }

        /// <summary>A click on a librarian in the right-hand list (UILibrarianCharacterListPanel.OnSelect).</summary>
        public static JsonObject SelectLibrarian(int slot)
        {
            if (!ListShown())
            {
                throw new ToolException("This screen has no librarian list (a floor's librarians, a librarian's key page or combat page screen, or reception setup).");
            }
            if (Flow.PopupOpen() || Flow.Overlay() != null)
            {
                throw new ToolException("Close the open popup or window first.");
            }
            UI.UIController ui = UI.UIController.Instance;
            UILibrarianCharacterListPanel panel = ui.GetUIPanel(UIPanelType.CharacterList_Right) as UILibrarianCharacterListPanel;
            UICharacterList list = panel != null ? ListOf(panel) : null;
            if (list == null || list.slotList == null)
            {
                throw new ToolException("The librarian list isn't drawn yet. Call wait_for_input.");
            }
            LibraryFloorModel floor = LibraryModel.Instance.GetFloor(ui.CurrentSephirah);
            List<UnitDataModel> units = floor.GetUnitDataList();
            if (slot < 0 || slot >= units.Count)
            {
                throw new ToolException("The " + ui.CurrentSephirah + " floor has no librarian in slot " + slot + ".");
            }
            UnitDataModel unit = (slot == 0 ? Library.PatronStandIn(floor) : null) ?? units[slot];
            UICharacterSlot target = list.slotList.Find(s => s != null && s.gameObject.activeInHierarchy && s._unitData == unit)
                ?? throw new ToolException(unit.name + " isn't in the list this screen shows.");
            bool bluePrimary = LibraryModel.Instance.PlayHistory.Start_TheBlueReverberationPrimaryBattle == 1;
            if (unit.IsLockUnit() || (bluePrimary && unit.isLockUnitForBluePrimary()))
            {
                throw new ToolException(unit.name + " is locked (faded in the list) and can't be selected.");
            }
            // The slot's own click (UICharacterSlot.OnSelect via UICharacterList.OnSelect) also moves the list's
            // selection frame; the panel's OnSelect alone left the frame on the previous librarian.
            target.OnSelect();
            return new JsonObject { { "ok", true }, { "selected", unit.name }, { "screen", ui.CurrentUIPhase.ToString() } };
        }

        /// <summary>The setup screen's two buttons above the center panel: the floor view and the act (wave) list.</summary>
        public static JsonObject SetView(bool acts)
        {
            UIBattleSettingPanel panel = Flow.RequireSetup();
            if (ActsShown(panel) != acts)
            {
                if (acts)
                {
                    panel.OnClickWaveButton();
                }
                else
                {
                    panel.OnClickFloorButton();
                }
            }
            return new JsonObject { { "ok", true }, { "view", ActsShown(panel) ? "acts" : "floor" } };
        }

        /// <summary>
        /// The key page or combat page area of the selected librarian's panel: opens (or switches) the edit panel
        /// (UIBattleSettingLibrarianInfoPanel.OnPointerClickEquipPage / OnPointerClickBattlePageSlot). Its close
        /// button is "close".
        /// </summary>
        public static JsonObject OpenEditor(string tab)
        {
            UIBattleSettingPanel panel = Flow.RequireSetup();
            if (Flow.PopupOpen())
            {
                throw new ToolException("A popup is open; answer it first.");
            }
            if (tab == "close")
            {
                if (panel.EditPanel.GetActiveState())
                {
                    panel.OnClickCloseEditPage();
                }
                return new JsonObject { { "ok", true }, { "editor", "closed" } };
            }
            UnitDataModel unit = UI.UIController.Instance.CurrentUnit
                ?? throw new ToolException("Select a librarian first (select_librarian).");
            if (LibraryModel.Instance.GetEndContentState() == UIEndContentsState.KeterCompleteOpen)
            {
                throw new ToolException("The game doesn't open the edit panel in this part of the story.");
            }
            if (Singleton<StageController>.Instance.GetStageModel().IsUsedSephirah(UI.UIController.Instance.CurrentSephirah))
            {
                throw new ToolException("This floor already fought in this reception; its librarians can't be edited now (the panel is greyed).");
            }
            panel.OnClickOpenEditPage(tab == "key_page" ? UIBattleSettingEditTap.EquipPage : UIBattleSettingEditTap.BattleCard);
            return new JsonObject
            {
                { "ok", panel.EditPanel.GetActiveState() },
                { "librarian", unit.name },
                { "editor", tab },
                { "next", tab == "key_page" ? "equip_key_page and get_inventory kind=key_pages work for this librarian." : "add_to_deck, remove_from_deck, clear_deck and get_inventory kind=combat_pages work for this librarian." },
            };
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using LOR_XML;
using HarmonyLib;
using RuinaMCP.Mcp;
using UI;
using UnityEngine;
using Workshop;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Customize Librarian (the Librarian Info tab's Customize button). The popup edits a preview copy
    /// (UICustomizePopup.previewData) and writes it to the librarian only on Apply (OnClickSave). These tools
    /// change the preview the way the popup's panels do and then redraw it, so nothing is kept until
    /// close_customization(save=true).
    /// </summary>
    internal static class Customization
    {
        private const int MinHeight = 140;
        private const int MaxHeight = 220;

        // The popup's dialogue tabs, in DialogType order.
        private static readonly string[] DialogueKeys = { "start_battle", "victory", "death", "ally_death", "kill" };

        public static UICustomizePopup OpenPopup()
        {
            UICustomizePopup popup = UICustomizePopup.Instance;
            return popup != null && popup.IsOpened() && popup.SelectedUnit != null ? popup : null;
        }

        private static UICustomizePopup RequirePopup()
        {
            return OpenPopup() ?? throw new ToolException("Customize Librarian isn't open. open_customization opens it from the Librarian Info tab.");
        }

        /// <summary>
        /// Whether the Librarian Info tab's Customize button can be clicked: shown and not greyed out. The tab greys
        /// it out (UILibrarianAppearanceInfoPanel.SetData / SetDisabledPanel) for a librarian whose items are locked
        /// (UnitDataModel.IsChangeItemLock) and for a floor whose panel is disabled while The Blue Reverberation's
        /// primary battle is under way, so open_customization is offered only when this holds.
        /// </summary>
        public static bool ButtonClickable(UILibrarianAppearanceInfoPanel panel)
        {
            UICustomGraphicObject button = panel != null ? panel.button_Customize : null;
            return button != null && button.gameObject.activeInHierarchy && button.interactable
                && (panel.unitData == null || !panel.unitData.IsChangeItemLock());
        }

        /// <summary>The Librarian Info tab's Customize button.</summary>
        public static JsonObject Open()
        {
            if (OpenPopup() != null)
            {
                return Read(false);
            }
            UILibrarianAppearanceInfoPanel panel = BattleSymbols.OpenPanel()
                ?? throw new ToolException("Open a librarian's Librarian Info tab first. Its Customize button opens the window.");
            if (!ButtonClickable(panel))
            {
                throw new ToolException("The Customize button is greyed out for this librarian, so the window can't be opened now.");
            }
            panel.OnClickCustomizeButton();
            if (OpenPopup() == null)
            {
                throw new ToolException("The Customize button didn't open the window.");
            }
            return Read(false);
        }

        public static JsonObject Read(bool presets)
        {
            UICustomizePopup popup = RequirePopup();
            UnitDataModel unit = popup.SelectedUnit;
            CustomizingSavedData data = popup.previewData;
            UnitCustomizingData look = data.LookData;
            CustomizingResourceLoader resources = Singleton<CustomizingResourceLoader>.Instance;

            var dialogue = new JsonObject();
            var presetLists = new JsonObject();
            for (int i = 0; i < DialogueKeys.Length; i++)
            {
                DialogData line = data.ScriptData.GetDialogData((DialogType)i);
                dialogue[DialogueKeys[i]] = new JsonObject
                {
                    { "text", data.ScriptData.GetDialogText((DialogType)i) },
                    { "preset", line?.xmlData?.dialogID },
                };
                if (presets)
                {
                    var list = new List<object>();
                    foreach (BattleDialog d in Singleton<BattleDialogXmlList>.Instance.GetDialogPresetByType((DialogType)i))
                    {
                        list.Add(new JsonObject { { "preset", d.dialogID }, { "text", d.dialogContent } });
                    }
                    presetLists[DialogueKeys[i]] = list;
                }
            }

            var outfits = new List<object>();
            foreach (BookXmlInfo info in OutfitOptions(unit))
            {
                outfits.Add(new JsonObject { { "id", info.id.id }, { "name", new BookModel(info).GetName() }, { "usable", OutfitUsable(unit, info) } });
            }

            var result = new JsonObject
            {
                { "librarian", unit.name },
                { "patron_librarian", unit.isSephirah },
                { "name", data.NameID > -1 ? Singleton<LibrariansNameXmlList>.Instance.GetName(data.NameID) : data.Name },
                { "title_prefix", TitleText(unit, data.PrefixID, true) },
                { "title_suffix", TitleText(unit, data.PostfixID, false) },
                { "look", new JsonObject
                    {
                        { "front_hair", look.frontHairID + 1 },
                        { "back_hair", look.backHairID + 1 },
                        { "eye", look.eyeID + 1 },
                        { "brow", look.browID + 1 },
                        { "mouth", look.mouthID + 1 },
                        { "hair_color", Hex(look.hairColor) },
                        { "eye_color", Hex(look.eyeColor) },
                        { "skin_color", Hex(look.skinColor) },
                        { "height", look.height },
                    }
                },
                { "look_counts", new JsonObject
                    {
                        { "front_hair", resources.NumberOfCustomizingResources(CustomizingLookType.FrontHair) },
                        { "back_hair", resources.NumberOfCustomizingResources(CustomizingLookType.BackHair) },
                        { "eye", resources.NumberOfEye() },
                        { "brow", resources.NumberOfBrow() },
                        { "mouth", resources.NumberOfMouth() },
                    }
                },
                { "outfit", data.customBookInfo == null ? null : new JsonObject { { "id", data.customBookInfo.id.id }, { "name", new BookModel(data.customBookInfo).GetName() } } },
                { "workshop_outfit", WorkshopOutfitJson(data.WorkshopSkinData) },
                { "appearance", data.appearanceType == Gender.M ? "b" : "a" },
                { "appearance_choosable", AppearanceChoosable(unit, data.customBookInfo) },
                { "dialogue", dialogue },
                { "title_options", new JsonObject { { "prefixes", TitleOptions(popup, true) }, { "suffixes", TitleOptions(popup, false) } } },
                { "outfit_options", outfits },
                { "workshop_outfit_options", WorkshopOutfitOptions() },
                { "unsaved_changes", !popup.originData.CheckSameAll(data) },
                { "next", unit.isSephirah
                    ? "A patron librarian keeps their name, look and lines: set_customization changes title, outfit and appearance. close_customization(save) keeps or drops the changes."
                    : "set_customization changes any of these in the preview; close_customization(save) keeps or drops them." },
            };
            if (presets)
            {
                result["dialogue_presets"] = presetLists;
            }
            return result;
        }

        /// <summary>What one set_customization call changes, checked in full before anything is changed.</summary>
        internal sealed class Plan
        {
            public string Name;
            public int? Prefix;
            public int? Suffix;
            public int? FrontHair;
            public int? BackHair;
            public int? Eye;
            public int? Brow;
            public int? Mouth;
            public Color? HairColor;
            public Color? EyeColor;
            public Color? SkinColor;
            public int? Height;
            public bool SetOutfit;
            public BookXmlInfo Outfit;
            public bool SetSkin;
            public WorkshopSkinData Skin;
            public string Appearance;
            public Dictionary<DialogType, string> Lines;
        }

        /// <summary>set_customization as steps for MainThread.Poll: see CustomizationSteps.</summary>
        public static Func<Step<JsonObject>> SetSteps(JsonObject args)
        {
            return UiAnimation.Steps(done => CustomizationSteps.Run(args, done));
        }

        /// <summary>Checks every argument of set_customization against the open window, before anything changes.</summary>
        internal static Plan ParseSet(UICustomizePopup popup, JsonObject args)
        {
            UnitDataModel unit = popup.SelectedUnit;
            CustomizingSavedData data = popup.previewData;
            CustomizingResourceLoader resources = Singleton<CustomizingResourceLoader>.Instance;

            if (unit.isSephirah)
            {
                foreach (string key in new[] { "name", "front_hair", "back_hair", "eye", "brow", "mouth", "hair_color", "eye_color", "skin_color", "height", "dialogue" })
                {
                    if (args.ContainsKey(key))
                    {
                        throw new ToolException("A patron librarian's " + key + " can't be customized; only title, outfit and appearance can.");
                    }
                }
            }

            // Check every argument before changing anything.
            string name = Args.OptionalStr(args, "name");
            if (name != null)
            {
                name = name.Trim();
                if (name.Length == 0)
                {
                    throw new ToolException("name can't be empty.");
                }
                int limit = popup.namePanel.GetComponentInChildren<TMPro.TMP_InputField>(true)?.characterLimit ?? 0;
                if (limit > 0 && name.Length > limit)
                {
                    throw new ToolException("name is longer than the game's " + limit + " characters.");
                }
            }
            int? prefix = args.ContainsKey("title_prefix") ? TitleId(popup, Args.Str(args, "title_prefix"), true) : (int?)null;
            int? suffix = args.ContainsKey("title_suffix") ? TitleId(popup, Args.Str(args, "title_suffix"), false) : (int?)null;
            int? frontHair = LookIndex(args, "front_hair", resources.NumberOfCustomizingResources(CustomizingLookType.FrontHair));
            int? backHair = LookIndex(args, "back_hair", resources.NumberOfCustomizingResources(CustomizingLookType.BackHair));
            int? eye = LookIndex(args, "eye", resources.NumberOfEye());
            int? brow = LookIndex(args, "brow", resources.NumberOfBrow());
            int? mouth = LookIndex(args, "mouth", resources.NumberOfMouth());
            Color? hairColor = ColorArg(args, "hair_color");
            Color? eyeColor = ColorArg(args, "eye_color");
            Color? skinColor = ColorArg(args, "skin_color");
            int? height = Args.OptionalInt(args, "height");
            if (height != null && (height < MinHeight || height > MaxHeight))
            {
                throw new ToolException("height runs from " + MinHeight + " to " + MaxHeight + ", like the window's slider.");
            }
            bool setOutfit = args.ContainsKey("outfit");
            BookXmlInfo outfit = setOutfit ? OutfitArg(unit, args["outfit"]) : null;
            bool setSkin = args.ContainsKey("workshop_outfit");
            if (setOutfit && setSkin)
            {
                throw new ToolException("Give outfit or workshop_outfit, not both: the window wears one or the other.");
            }
            WorkshopSkinData skin = setSkin ? WorkshopOutfitArg(args["workshop_outfit"]) : null;
            string appearance = Args.OptionalStr(args, "appearance");
            if (appearance != null)
            {
                appearance = appearance.Trim().ToLowerInvariant();
                if (appearance != "a" && appearance != "b")
                {
                    throw new ToolException("appearance is 'a' or 'b', the window's two Appearance Projection buttons.");
                }
                BookXmlInfo wears = setOutfit ? outfit : setSkin ? null : data.customBookInfo;
                if (!AppearanceChoosable(unit, wears))
                {
                    throw new ToolException("This outfit's appearance can't be chosen; the window's buttons are disabled.");
                }
            }
            var lines = new Dictionary<DialogType, string>();
            if (args["dialogue"] is JsonObject dialogue)
            {
                foreach (KeyValuePair<string, object> kv in dialogue)
                {
                    int i = Array.IndexOf(DialogueKeys, kv.Key);
                    if (i < 0)
                    {
                        throw new ToolException("dialogue has no line '" + kv.Key + "'. Lines: " + string.Join(", ", DialogueKeys) + ".");
                    }
                    lines[(DialogType)i] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture) ?? "";
                }
            }

            return new Plan
            {
                Name = name,
                Prefix = prefix,
                Suffix = suffix,
                FrontHair = frontHair,
                BackHair = backHair,
                Eye = eye,
                Brow = brow,
                Mouth = mouth,
                HairColor = hairColor,
                EyeColor = eyeColor,
                SkinColor = skinColor,
                Height = height,
                SetOutfit = setOutfit,
                Outfit = outfit,
                SetSkin = setSkin,
                Skin = skin,
                Appearance = appearance,
                Lines = lines,
            };
        }

        /// <summary>A dialogue preset whose id or text matches the line, as picking it from the list makes it, or null.</summary>
        internal static BattleDialog PresetLine(DialogType type, string text)
        {
            foreach (BattleDialog d in Singleton<BattleDialogXmlList>.Instance.GetDialogPresetByType(type))
            {
                if (d.dialogID == text || d.dialogContent == text)
                {
                    return d;
                }
            }
            return null;
        }

        internal static string DialogueKey(DialogType type)
        {
            return DialogueKeys[(int)type];
        }

        /// <summary>Apply (save=true) or leave without keeping the changes.</summary>
        public static JsonObject Close(bool save)
        {
            UICustomizePopup popup = RequirePopup();
            bool changed = !popup.originData.CheckSameAll(popup.previewData);
            if (save)
            {
                popup.OnClickSave();
            }
            else
            {
                // OnClickExit asks before dropping changes; drop them first, as its Yes does, so it closes at once.
                popup.previewData.Copy(popup.originData);
                popup.UpdatePreview();
                popup.OnClickExit();
            }
            return new JsonObject { { "ok", OpenPopup() == null }, { "saved", save && changed }, { "discarded", !save && changed } };
        }

        private static List<BookXmlInfo> OutfitOptions(UnitDataModel unit)
        {
            var list = new List<BookXmlInfo>();
            List<int> ids = Singleton<CustomCoreBookInventoryModel>.Instance.GetBookIdList_CustomCoreBook(unit.OwnerSephirah, unit.isSephirah);
            ids.Sort();
            foreach (int id in ids)
            {
                BookXmlInfo info = Singleton<BookXmlList>.Instance.GetData(id);
                if (info != null)
                {
                    list.Add(info);
                }
            }
            return list;
        }

        /// <summary>UIEquipPageCustomizeSlot.SetData's lock: melee and ranged pages take their own kind or hybrid; hybrid pages only hybrid.</summary>
        private static bool OutfitUsable(UnitDataModel unit, BookXmlInfo outfit)
        {
            EquipRangeType own = unit.bookItem.ClassInfo.RangeType;
            return outfit.RangeType == EquipRangeType.Hybrid || (own != EquipRangeType.Hybrid && outfit.RangeType == own);
        }

        private static BookXmlInfo OutfitArg(UnitDataModel unit, object value)
        {
            string text = Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? "";
            if (text.Length == 0 || text == "0" || text.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            List<BookXmlInfo> options = OutfitOptions(unit);
            BookXmlInfo match = int.TryParse(text, out int id)
                ? options.Find(o => o.id.id == id)
                : options.Find(o => string.Equals(new BookModel(o).GetName(), text, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                throw new ToolException("No outfit '" + text + "' in this librarian's list; get_customization lists outfit_options.");
            }
            if (!OutfitUsable(unit, match))
            {
                throw new ToolException(new BookModel(match).GetName() + " is locked for this librarian: its range type doesn't fit their key page.");
            }
            return match;
        }

        /// <summary>
        /// Skins from Workshop mods, as the outfit panel's Workshop button lists them
        /// (CustomizingResourceLoader.GetWorkshopSkinDataAll). The window shows no button when there are none.
        /// </summary>
        private static List<object> WorkshopOutfitOptions()
        {
            var list = new List<object>();
            foreach (WorkshopSkinData skin in Singleton<CustomizingResourceLoader>.Instance.GetWorkshopSkinDataAll())
            {
                list.Add(new JsonObject { { "id", skin.id }, { "name", SkinName(skin) } });
            }
            return list;
        }

        private static JsonObject WorkshopOutfitJson(string folder)
        {
            if (string.IsNullOrEmpty(folder))
            {
                return null;
            }
            WorkshopSkinData skin = Singleton<CustomizingResourceLoader>.Instance.GetWorkshopSkinData(folder);
            // A skin whose mod is no longer loaded is still saved on the librarian.
            return skin != null ? new JsonObject { { "id", skin.id }, { "name", SkinName(skin) } } : new JsonObject { { "name", folder } };
        }

        private static string SkinName(WorkshopSkinData skin)
        {
            return string.IsNullOrEmpty(skin.dataName) ? skin.contentFolderIdx : skin.dataName;
        }

        /// <summary>A workshop_outfit argument: an id or name from workshop_outfit_options, or null to take it off.</summary>
        private static WorkshopSkinData WorkshopOutfitArg(object value)
        {
            string text = Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? "";
            if (text.Length == 0 || text == "0" || text.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            List<WorkshopSkinData> skins = Singleton<CustomizingResourceLoader>.Instance.GetWorkshopSkinDataAll();
            WorkshopSkinData match = skins.Find(k => k.id.ToString(CultureInfo.InvariantCulture) == text)
                ?? skins.Find(k => string.Equals(SkinName(k), text, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                throw new ToolException(skins.Count == 0
                    ? "No Workshop mod adds outfits, so the window shows no Workshop button."
                    : "No Workshop outfit '" + text + "'; get_customization lists workshop_outfit_options.");
            }
            return match;
        }

        /// <summary>UICustomizeClothsPanel.SetAppearanceButton: the outfit's (or key page's) gender decides.</summary>
        private static bool AppearanceChoosable(UnitDataModel unit, BookXmlInfo outfit)
        {
            BookXmlInfo info = outfit ?? unit.bookItem.ClassInfo;
            return info.gender == Gender.M || (info.gender == Gender.F && unit.gender != Gender.M);
        }

        private static List<GiftModel> Titles(UICustomizePopup popup, bool prefix)
        {
            return Traverse.Create(popup.namePanel).Field(prefix ? "prefixGiftData" : "postfixGiftData").GetValue<List<GiftModel>>() ?? new List<GiftModel>();
        }

        private static List<object> TitleOptions(UICustomizePopup popup, bool prefix)
        {
            var list = new List<object>();
            foreach (GiftModel g in Titles(popup, prefix))
            {
                list.Add(prefix ? g.GiftPrefix : g.GiftPostfix);
            }
            return list;
        }

        private static string TitleText(UnitDataModel unit, int id, bool prefix)
        {
            if (id == 0)
            {
                return null;
            }
            GiftModel gift = unit.giftInventory.GetAllGiftsListForTitle().Find(g => g.GetGiftClassInfoId() == id);
            return gift == null ? null : prefix ? gift.GiftPrefix : gift.GiftPostfix;
        }

        private static int TitleId(UICustomizePopup popup, string text, bool prefix)
        {
            text = text?.Trim() ?? "";
            if (text.Length == 0)
            {
                // Deselecting a title (UICustomizeNamePanel.DeselectTitle) sets it to 0.
                return 0;
            }
            GiftModel match = Titles(popup, prefix).Find(g => string.Equals(prefix ? g.GiftPrefix : g.GiftPostfix, text, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                throw new ToolException("No title " + (prefix ? "prefix" : "suffix") + " '" + text + "'; get_customization lists title_options.");
            }
            return match.GetGiftClassInfoId();
        }

        private static int? LookIndex(JsonObject args, string key, int count)
        {
            // The window numbers each style from 1; the data counts from 0.
            int? value = Args.OptionalInt(args, key);
            if (value != null && (value < 1 || value > count))
            {
                throw new ToolException(key + " runs from 1 to " + count + ", as the window numbers them.");
            }
            return value - 1;
        }

        private static Color? ColorArg(JsonObject args, string key)
        {
            string text = Args.OptionalStr(args, key);
            if (text == null)
            {
                return null;
            }
            text = text.Trim();
            if (!text.StartsWith("#", StringComparison.Ordinal))
            {
                text = "#" + text;
            }
            if (text.Length != 7 || !ColorUtility.TryParseHtmlString(text, out Color color))
            {
                throw new ToolException(key + " must be a colour like '#a05030'.");
            }
            return color;
        }

        private static string Hex(Color c)
        {
            return "#" + ColorUtility.ToHtmlStringRGB(c).ToLowerInvariant();
        }
    }
}

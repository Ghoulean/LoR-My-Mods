using System;
using System.Collections.Generic;
using HarmonyLib;
using LOR_XML;
using RuinaMCP.Mcp;
using TMPro;
using UI;
using UnityEngine;
using UnityEngine.UI;
using Workshop;

namespace RuinaMCP.Game
{
    /// <summary>
    /// set_customization played out as a player's clicks in the Customize Librarian window, section by section in
    /// the window's own order: name and title (the name typed, or picked from the name list; then the title lists),
    /// battle lines, hair (bangs, back hair, hair colour), face (eyes, brows, mouth, skin colour, eye colour), then
    /// clothes (height, outfit, appearance projection). A section with nothing to change is skipped. Text is typed a
    /// letter at a time; the paged lists (titles, hair, face) step with their arrows; the scrolled lists (battle
    /// lines, outfits) scroll; a colour is picked as hue, then saturation, then value. Every argument is checked
    /// before the first click (Customization.ParseSet), so a refused call shows nothing. Main thread only.
    /// </summary>
    internal static class CustomizationSteps
    {
        /// <summary>Between sections, and between the parts of one.</summary>
        private const int SectionMs = 80;

        /// <summary>Between the hue, saturation and value picks of a colour.</summary>
        private const int ColorPickMs = 100;

        /// <summary>The name list's Shuffle presses tried before the name is dealt into the list.</summary>
        private const int MaxShuffles = 2;

        public static IEnumerator<int> Run(JsonObject args, Action<JsonObject> done)
        {
            UICustomizePopup popup = Customization.OpenPopup()
                ?? throw new ToolException("Customize Librarian isn't open. open_customization opens it from the Librarian Info tab.");
            Customization.Plan plan = Customization.ParseSet(popup, args);
            CustomizingSavedData data = popup.previewData;
            UnitCustomizingData look = data.LookData;
            var sections = new List<Func<IEnumerator<int>>>();

            // ---- name and title ----
            int presetName = plan.Name != null ? PresetNameId(plan.Name) : -1;
            bool nameChanges = plan.Name != null && (presetName >= 0 ? data.NameID != presetName : data.NameID != -1 || data.Name != plan.Name);
            bool prefixChanges = plan.Prefix != null && plan.Prefix != data.PrefixID;
            bool suffixChanges = plan.Suffix != null && plan.Suffix != data.PostfixID;
            if (nameChanges || prefixChanges || suffixChanges)
            {
                sections.Add(() => NameSection(popup, plan, presetName, nameChanges, prefixChanges, suffixChanges));
            }

            // ---- battle lines ----
            foreach (KeyValuePair<DialogType, string> line in plan.Lines)
            {
                if (LineChanges(data, line.Key, line.Value))
                {
                    DialogType type = line.Key;
                    string text = line.Value;
                    sections.Add(() => LineSection(popup, type, text));
                }
            }

            // ---- hair ----
            bool front = plan.FrontHair != null && plan.FrontHair != look.frontHairID;
            bool back = plan.BackHair != null && plan.BackHair != look.backHairID;
            bool hairColor = plan.HairColor != null && !SameColor(plan.HairColor.Value, look.hairColor);
            if (front || back || hairColor)
            {
                sections.Add(() => HairSection(popup, plan, front, back, hairColor));
            }

            // ---- face ----
            bool eye = plan.Eye != null && plan.Eye != look.eyeID;
            bool brow = plan.Brow != null && plan.Brow != look.browID;
            bool mouth = plan.Mouth != null && plan.Mouth != look.mouthID;
            bool skinColor = plan.SkinColor != null && !SameColor(plan.SkinColor.Value, look.skinColor);
            bool eyeColor = plan.EyeColor != null && !SameColor(plan.EyeColor.Value, look.eyeColor);
            if (eye || brow || mouth || skinColor || eyeColor)
            {
                sections.Add(() => FaceSection(popup, plan, eye, brow, mouth, skinColor, eyeColor));
            }

            // ---- clothes ----
            bool height = plan.Height != null && plan.Height != look.height;
            bool outfit = plan.SetOutfit && (plan.Outfit == null
                ? data.customBookInfo != null || !string.IsNullOrEmpty(data.WorkshopSkinData)
                : data.customBookInfo == null || data.customBookInfo.id != plan.Outfit.id);
            bool skin = plan.SetSkin && (plan.Skin == null
                ? !string.IsNullOrEmpty(data.WorkshopSkinData) || data.customBookInfo != null
                : data.WorkshopSkinData != plan.Skin.contentFolderIdx);
            bool appearance = plan.Appearance != null;
            if (height || outfit || skin || appearance)
            {
                sections.Add(() => ClothesSection(popup, plan, height, outfit, skin, appearance));
            }

            for (int i = 0; i < sections.Count; i++)
            {
                if (i > 0)
                {
                    yield return SectionMs;
                }
                IEnumerator<int> section = sections[i]();
                while (section.MoveNext())
                {
                    yield return section.Current;
                }
            }
            if (sections.Count > 0)
            {
                Alive(popup);
                popup.UpdatePreview();
                yield return UiAnimation.PauseMs;
            }
            done(Customization.Read(false));
        }

        // ---------- sections ----------

        private static IEnumerator<int> NameSection(UICustomizePopup popup, Customization.Plan plan, int presetName, bool name, bool prefix, bool suffix)
        {
            IEnumerator<int> step = OpenTab(popup, 0);
            while (step.MoveNext())
            {
                yield return step.Current;
            }
            UICustomizeNamePanel panel = popup.namePanel;
            if (name)
            {
                step = presetName >= 0 ? PickName(popup, panel, presetName) : TypeName(popup, panel, plan.Name);
                while (step.MoveNext())
                {
                    yield return step.Current;
                }
            }
            if (prefix || suffix)
            {
                if (!panel.titlePanel.activeInHierarchy)
                {
                    // The window hides the title lists until this floor unlocks them; set as before, unseen.
                    popup.previewData.PrefixID = plan.Prefix ?? popup.previewData.PrefixID;
                    popup.previewData.PostfixID = plan.Suffix ?? popup.previewData.PostfixID;
                    popup.UpdateNamePanel();
                    yield break;
                }
                if (name)
                {
                    yield return SectionMs;
                }
                if (prefix)
                {
                    step = PickTitle(popup, panel, true, plan.Prefix.Value);
                    while (step.MoveNext())
                    {
                        yield return step.Current;
                    }
                }
                if (suffix)
                {
                    if (prefix)
                    {
                        yield return SectionMs;
                    }
                    step = PickTitle(popup, panel, false, plan.Suffix.Value);
                    while (step.MoveNext())
                    {
                        yield return step.Current;
                    }
                }
            }
        }

        private static IEnumerator<int> LineSection(UICustomizePopup popup, DialogType type, string text)
        {
            IEnumerator<int> step = OpenTab(popup, 4 + (int)type);
            while (step.MoveNext())
            {
                yield return step.Current;
            }
            UICustomizeScriptPanel panel = popup.scriptPanel;
            BattleDialog preset = Customization.PresetLine(type, text);
            if (preset != null)
            {
                // Scroll the preset list to the line, then click it (UICustomizeScriptSlot.OnPointerClick).
                List<UICustomizeScriptSlot> slots = Traverse.Create(panel).Field("slotData").GetValue<List<UICustomizeScriptSlot>>();
                UICustomizeScriptSlot slot = slots.Find(x => x != null && x.battleDialog != null && x.battleDialog.dialogID == preset.dialogID);
                if (slot != null)
                {
                    bool scrolled = false;
                    step = ScrollLineList(panel, slot, s => scrolled = s);
                    while (step.MoveNext())
                    {
                        yield return step.Current;
                    }
                    if (scrolled)
                    {
                        yield return UiAnimation.PauseMs;
                    }
                    Alive(popup);
                    panel.SelectSlot(slot);
                    slot.SetHighlight(true);
                    yield return UiAnimation.PauseMs;
                    yield break;
                }
            }
            // Type the line into the box (UICustomizeScriptPanel.OnStartEditDialog / OnEndEditDialog).
            TMP_InputField field = Traverse.Create(panel).Field("inputField").GetValue<TMP_InputField>();
            panel.OnStartEditDialog();
            step = Type(popup, field, text);
            while (step.MoveNext())
            {
                yield return step.Current;
            }
            panel.OnEndEditDialog();
            yield return UiAnimation.PauseMs;
        }

        private static IEnumerator<int> HairSection(UICustomizePopup popup, Customization.Plan plan, bool front, bool back, bool color)
        {
            IEnumerator<int> step = OpenTab(popup, 1);
            while (step.MoveNext())
            {
                yield return step.Current;
            }
            UICustomizeHairPanel panel = popup.hairPanel;
            Traverse t = Traverse.Create(panel);
            bool first = true;
            if (front)
            {
                first = false;
                step = PickLook(popup, plan.FrontHair.Value,
                    () => t.Field("frontHairListIdx").GetValue<int>(),
                    t.Field("frontHairSlotList").GetValue<List<UICustomizeSingleSlot>>().Count,
                    () => panel.OnClickArrowButton(1), () => panel.OnClickArrowButton(2),
                    () => Find(t.Field("frontHairSlotList").GetValue<List<UICustomizeSingleSlot>>(), plan.FrontHair.Value),
                    slot => panel.OnSelectLook(CustomizingLookType.FrontHair, slot));
                while (step.MoveNext())
                {
                    yield return step.Current;
                }
            }
            if (back)
            {
                if (!first)
                {
                    yield return SectionMs;
                }
                first = false;
                step = PickLook(popup, plan.BackHair.Value,
                    () => t.Field("backHairListIdx").GetValue<int>(),
                    t.Field("backHairSlotList").GetValue<List<UICustomizeSingleSlot>>().Count,
                    () => panel.OnClickArrowButton(3), () => panel.OnClickArrowButton(4),
                    () => Find(t.Field("backHairSlotList").GetValue<List<UICustomizeSingleSlot>>(), plan.BackHair.Value),
                    slot => panel.OnSelectLook(CustomizingLookType.BackHair, slot));
                while (step.MoveNext())
                {
                    yield return step.Current;
                }
            }
            if (color)
            {
                if (!first)
                {
                    yield return SectionMs;
                }
                step = PickColor(popup, t.Field("colorPicker").GetValue<CustomHSVColorPicker>(), plan.HairColor.Value, panel.ColorUpdated);
                while (step.MoveNext())
                {
                    yield return step.Current;
                }
            }
        }

        private static IEnumerator<int> FaceSection(UICustomizePopup popup, Customization.Plan plan, bool eye, bool brow, bool mouth, bool skinColor, bool eyeColor)
        {
            IEnumerator<int> step = OpenTab(popup, 2);
            while (step.MoveNext())
            {
                yield return step.Current;
            }
            UICustomizeFacePanel panel = popup.facePanel;
            Traverse t = Traverse.Create(panel);
            UICustomTabsController tabs = t.Field("tabsController").GetValue<UICustomTabsController>();
            List<UICustomizeTripleSlot> slots = t.Field("FaceSlotList").GetValue<List<UICustomizeTripleSlot>>();
            var parts = new List<(bool on, int tab, string idx, int value, CustomizingLookType type)>
            {
                (eye, 0, "eyeListIdx", plan.Eye ?? 0, CustomizingLookType.Eye),
                (brow, 1, "browListIdx", plan.Brow ?? 0, CustomizingLookType.Brow),
                (mouth, 2, "mouthListIdx", plan.Mouth ?? 0, CustomizingLookType.Mouth),
            };
            bool first = true;
            foreach (var part in parts)
            {
                if (!part.on)
                {
                    continue;
                }
                if (!first)
                {
                    yield return SectionMs;
                }
                first = false;
                if (tabs.GetCurrentIndex() != part.tab)
                {
                    // The Eyes / Eyebrows / Mouth tabs above the list (UICustomTabsController.OnSelectTab).
                    Alive(popup);
                    tabs.OnSelectTab(part.tab);
                    yield return SectionMs;
                }
                var p = part;
                step = PickLook(popup, p.value,
                    () => t.Field(p.idx).GetValue<int>(), slots.Count,
                    () => panel.OnClickArrowButton(1), () => panel.OnClickArrowButton(2),
                    () => Find(slots, p.value),
                    slot => panel.OnSelectLook(p.type, slot));
                while (step.MoveNext())
                {
                    yield return step.Current;
                }
            }
            if (skinColor)
            {
                if (!first)
                {
                    yield return SectionMs;
                }
                first = false;
                step = PickColor(popup, t.Field("skinColorPicker").GetValue<CustomHSVColorPicker>(), plan.SkinColor.Value, panel.FaceColorUpdated);
                while (step.MoveNext())
                {
                    yield return step.Current;
                }
            }
            if (eyeColor)
            {
                if (!first)
                {
                    yield return SectionMs;
                }
                step = PickColor(popup, t.Field("eyeColorPicker").GetValue<CustomHSVColorPicker>(), plan.EyeColor.Value, panel.EyeColorUpdated);
                while (step.MoveNext())
                {
                    yield return step.Current;
                }
            }
        }

        private static IEnumerator<int> ClothesSection(UICustomizePopup popup, Customization.Plan plan, bool height, bool outfit, bool skin, bool appearance)
        {
            IEnumerator<int> step = OpenTab(popup, 3);
            while (step.MoveNext())
            {
                yield return step.Current;
            }
            UICustomizeClothsPanel panel = popup.clothsPanel;
            bool first = true;
            if (height)
            {
                first = false;
                step = SlideHeight(popup, panel, plan.Height.Value);
                while (step.MoveNext())
                {
                    yield return step.Current;
                }
            }
            if (outfit || skin)
            {
                if (!first)
                {
                    yield return SectionMs;
                }
                first = false;
                step = PickOutfit(popup, panel, plan);
                while (step.MoveNext())
                {
                    yield return step.Current;
                }
            }
            if (appearance)
            {
                bool forB = plan.Appearance == "b";
                if ((popup.previewData.appearanceType == Gender.M) != forB)
                {
                    if (!first)
                    {
                        yield return SectionMs;
                    }
                    // The Appearance Projection buttons.
                    Alive(popup);
                    panel.OnClickGenderAppearanceForMale(forB);
                    yield return UiAnimation.PauseMs;
                }
            }
        }

        // ---------- controls ----------

        /// <summary>A tab on the window's left (UICustomizeMainTap.OnClickScriptButton), then a moment for it to show.</summary>
        private static IEnumerator<int> OpenTab(UICustomizePopup popup, int index)
        {
            Alive(popup);
            Traverse.Create(popup).Field("mainTap").GetValue<UICustomizeMainTap>().OnClickScriptButton(index);
            yield return SectionMs;
        }

        /// <summary>Types text into a box a letter at a time, as a player does; the caller starts and ends the edit.</summary>
        private static IEnumerator<int> Type(UICustomizePopup popup, TMP_InputField field, string text)
        {
            // Clear what's there first, as selecting it all and typing over it does.
            field.text = "";
            yield return UiAnimation.KeystrokeMs;
            for (int n = 1; n <= text.Length; n++)
            {
                Alive(popup);
                field.text = text.Substring(0, n);
                yield return UiAnimation.KeystrokeMs;
            }
        }

        private static IEnumerator<int> TypeName(UICustomizePopup popup, UICustomizeNamePanel panel, string name)
        {
            // UICustomizeNamePanel.OnStartEditNameInputField / OnEndEditNameInputField: a typed name is a custom one.
            panel.OnStartEditNameInputField();
            IEnumerator<int> step = Type(popup, panel.inputField, name);
            while (step.MoveNext())
            {
                yield return step.Current;
            }
            panel.OnEndEditNameInputField();
            yield return UiAnimation.PauseMs;
        }

        /// <summary>
        /// A name from the game's name list. The list shows a random handful of names; Shuffle deals another. It's
        /// pressed until the name shows, at most MaxShuffles times, and then the name is dealt into the list.
        /// </summary>
        private static IEnumerator<int> PickName(UICustomizePopup popup, UICustomizeNamePanel panel, int id)
        {
            List<UICustomizeNameTitleSlot> slots = Traverse.Create(panel).Field("nameSlotList").GetValue<List<UICustomizeNameTitleSlot>>();
            Func<UICustomizeNameTitleSlot> shown = () => slots.Find(x => x != null && x.gameObject.activeInHierarchy && x.ID == id);
            for (int i = 0; i < MaxShuffles && shown() == null; i++)
            {
                Alive(popup);
                panel.OnClickShuffleNameListButton();
                yield return UiAnimation.PauseMs;
            }
            UICustomizeNameTitleSlot slot = shown();
            if (slot == null && slots.Count > 0)
            {
                slot = slots[UnityEngine.Random.Range(0, slots.Count)];
                slot.InitName(id, panel, true);
            }
            Alive(popup);
            // UICustomizeNameTitleSlot.OnPointerClick for a name.
            panel.OnSelectName(id);
            slot?.SetHighlight(true);
            yield return UiAnimation.PauseMs;
        }

        /// <summary>A title prefix or suffix: step its list to the title with the arrows, then click it (0 clears it).</summary>
        private static IEnumerator<int> PickTitle(UICustomizePopup popup, UICustomizeNamePanel panel, bool prefix, int id)
        {
            Traverse t = Traverse.Create(panel);
            List<GiftModel> titles = t.Field(prefix ? "prefixGiftData" : "postfixGiftData").GetValue<List<GiftModel>>();
            List<UICustomizeNameTitleSlot> slots = t.Field(prefix ? "prefixSlotList" : "postfixSlotList").GetValue<List<UICustomizeNameTitleSlot>>();
            // Clearing a title is a click on the selected one (DeselectTitle).
            int target = id == 0 ? (prefix ? popup.previewData.PrefixID : popup.previewData.PostfixID) : id;
            int index = titles.FindIndex(g => g.GetGiftClassInfoId() == target);
            if (index < 0)
            {
                if (prefix)
                {
                    popup.previewData.PrefixID = id;
                }
                else
                {
                    popup.previewData.PostfixID = id;
                }
                popup.UpdateNamePanel();
                yield break;
            }
            IEnumerator<int> step = PageTo(popup, index, slots.Count,
                () => t.Field(prefix ? "prefixListIdx" : "postfixListIdx").GetValue<int>(),
                () => panel.OnClickArrowButton(prefix ? 1 : 3), () => panel.OnClickArrowButton(prefix ? 2 : 4));
            while (step.MoveNext())
            {
                yield return step.Current;
            }
            Alive(popup);
            UICustomizeNameTitleSlot slot = slots.Find(x => x != null && x.gameObject.activeInHierarchy && x.ID == target);
            if (id == 0)
            {
                if (slot != null)
                {
                    panel.DeselectTitle(slot);
                    slot.SetHighlight(false);
                }
            }
            else if (slot != null)
            {
                panel.OnSelectTitle(slot);
                slot.SetHighlight(true);
            }
            yield return UiAnimation.PauseMs;
        }

        /// <summary>A hair or face style: step the list to it with the arrows, then click it.</summary>
        private static IEnumerator<int> PickLook<TSlot>(UICustomizePopup popup, int id, Func<int> listIdx, int visible,
            Action left, Action right, Func<TSlot> slot, Action<TSlot> click) where TSlot : UICustomizeLookSlot
        {
            IEnumerator<int> step = PageTo(popup, id, visible, listIdx, left, right);
            while (step.MoveNext())
            {
                yield return step.Current;
            }
            Alive(popup);
            TSlot target = slot();
            if (target != null)
            {
                click(target);
            }
            yield return UiAnimation.PauseMs;
        }

        private static TSlot Find<TSlot>(List<TSlot> slots, int id) where TSlot : UICustomizeLookSlot
        {
            return slots.Find(x => x != null && x.gameObject.activeInHierarchy && x.ID == id);
        }

        /// <summary>
        /// Steps a paged list (one entry per arrow press) until the entry at index shows, the presses spread over
        /// UiAnimation.ScrollMs, then pauses if it moved. 'visible' is how many entries the list shows at once.
        /// </summary>
        private static IEnumerator<int> PageTo(UICustomizePopup popup, int index, int visible, Func<int> listIdx, Action left, Action right)
        {
            int first = listIdx();
            int presses = index < first ? first - index : index >= first + visible ? index - (first + visible - 1) : 0;
            if (presses == 0)
            {
                yield break;
            }
            int perPress = UiAnimation.ScrollMs / presses;
            for (int i = 0; i < presses; i++)
            {
                Alive(popup);
                int before = listIdx();
                if (index < before)
                {
                    left();
                }
                else if (index >= before + visible)
                {
                    right();
                }
                if (listIdx() == before)
                {
                    break;
                }
                yield return perPress;
            }
            yield return UiAnimation.PauseMs;
        }

        /// <summary>
        /// A colour on one of the window's HSV pickers: hue, then saturation, then value, each as a click on its bar
        /// (CustomHSVColorPicker.SetPointerFocus + VectorUpdate), with a pause between. The game stores the RGB the
        /// picks make; the exact colour asked for is set at the end, so float rounding can't change it.
        /// </summary>
        private static IEnumerator<int> PickColor(UICustomizePopup popup, CustomHSVColorPicker picker, Color target, Action applied)
        {
            Vector3 hsv = CustomHSVColorPicker.RGBToHSV(target);
            float[] values = { hsv.x / 5.9999f, hsv.y, hsv.z };
            Traverse t = Traverse.Create(picker);
            for (int bar = 0; bar < 3; bar++)
            {
                Alive(popup);
                picker.SetPointerFocus(bar);
                t.Method("VectorUpdate", new[] { typeof(Vector2) }).GetValue(new Vector2(values[bar], values[bar]));
                yield return bar < 2 ? ColorPickMs : 0;
            }
            Alive(popup);
            picker.SetStartColor(target);
            applied();
            yield return UiAnimation.PauseMs;
        }

        /// <summary>The height slider dragged to the value over UiAnimation.ScrollMs (UISizeSliderBar.OnValueChanged).</summary>
        private static IEnumerator<int> SlideHeight(UICustomizePopup popup, UICustomizeClothsPanel panel, int height)
        {
            UISizeSliderBar bar = Traverse.Create(panel).Field("sizeSlider").GetValue<UISizeSliderBar>();
            Slider slider = Traverse.Create(bar).Field("slider").GetValue<Slider>();
            float from = slider.value;
            float start = UiAnimation.Now;
            float f;
            do
            {
                Alive(popup);
                f = (UiAnimation.Now - start) * 1000f / UiAnimation.ScrollMs;
                slider.value = Mathf.Round(Mathf.Lerp(from, height, UiAnimation.Ease(f)));
                bar.OnValueChanged();
                yield return 0;
            }
            while (f < 1f);
            slider.value = height;
            bar.OnValueChanged();
            yield return UiAnimation.PauseMs;
        }

        /// <summary>
        /// An outfit or workshop outfit from the clothes tab's list: switch the list to the right kind, scroll it to
        /// the entry and click it (UIEquipPageCustomizePanel.OnSelectSlot). Taking one off is the Unequip button.
        /// </summary>
        private static IEnumerator<int> PickOutfit(UICustomizePopup popup, UICustomizeClothsPanel panel, Customization.Plan plan)
        {
            bool workshop = plan.SetSkin;
            if ((workshop && plan.Skin == null) || (!workshop && plan.Outfit == null))
            {
                Alive(popup);
                panel.OnClickUnequip();
                yield return UiAnimation.PauseMs;
                yield break;
            }
            UIEquipPageCustomizePanel list = Traverse.Create(panel).Field("EquipPageCustomizePanel").GetValue<UIEquipPageCustomizePanel>();
            if (list.isWorkshop != workshop)
            {
                // The Workshop button toggles the list between key pages and workshop outfits.
                Alive(popup);
                panel.OnClickWorkshop();
                yield return SectionMs;
            }
            int id = workshop ? plan.Skin.id : plan.Outfit.id.id;
            List<int> listed = Traverse.Create(list).Field("filteredBookIdList").GetValue<List<int>>();
            int index = listed.IndexOf(id);
            bool scrolled = false;
            IEnumerator<int> scroll = GridScroll.ScrollIntoView(list, index, listed.Count, s => scrolled = s);
            while (scroll.MoveNext())
            {
                Alive(popup);
                yield return scroll.Current;
            }
            if (scrolled)
            {
                yield return UiAnimation.PauseMs;
            }
            Alive(popup);
            List<UIEquipPageCustomizeSlot> slots = Traverse.Create(list).Field("bookSlotList").GetValue<List<UIEquipPageCustomizeSlot>>();
            UIEquipPageCustomizeSlot slot = slots.Find(x => x != null && x.gameObject.activeInHierarchy
                && (workshop ? x.workshopData != null && x.workshopData.id == id : x.bookModel != null && x.bookModel.ClassInfo.id == plan.Outfit.id));
            if (slot != null)
            {
                list.OnSelectSlot(slot);
            }
            else if (workshop)
            {
                // Not in the list (a filter hides it): set it as the list's click would.
                panel.OnSelectCostume(plan.Skin);
            }
            else
            {
                popup.previewData.customBookInfo = plan.Outfit;
                popup.previewData.WorkshopSkinData = "";
                panel.SetAppearanceButton();
                panel.UpdatePanel();
            }
            yield return UiAnimation.PauseMs;
        }

        /// <summary>Scrolls the battle-line presets so the slot shows, as UICustomizeScriptPanel.OnEnteredSlot places it.</summary>
        private static IEnumerator<int> ScrollLineList(UICustomizeScriptPanel panel, UICustomizeScriptSlot slot, Action<bool> scrolled)
        {
            UIScrollbarController bar = Traverse.Create(panel).Field("scrollBar").GetValue<UIScrollbarController>();
            RectTransform content = bar.TargetContent;
            float view = bar.ScrollRect.GetComponent<RectTransform>().rect.height;
            float top = -slot.rect.anchoredPosition.y;
            float height = slot.rect.rect.height;
            float from = content.anchoredPosition.y;
            if (top - height / 2f >= from && top + height / 2f <= from + view)
            {
                scrolled(false);
                yield break;
            }
            float to = Mathf.Max(0f, -400f - slot.rect.anchoredPosition.y);
            if (content.rect.height > view && content.rect.height - to < view)
            {
                to = content.rect.height - view;
            }
            scrolled(true);
            float start = UiAnimation.Now;
            float f;
            do
            {
                f = (UiAnimation.Now - start) * 1000f / UiAnimation.ScrollMs;
                bar.ScrollRect.StopMovement();
                Vector2 pos = content.anchoredPosition;
                pos.y = Mathf.Lerp(from, to, UiAnimation.Ease(f));
                content.anchoredPosition = pos;
                yield return 0;
            }
            while (f < 1f);
        }

        // ---------- helpers ----------

        private static void Alive(UICustomizePopup popup)
        {
            if (Customization.OpenPopup() != popup)
            {
                throw new ToolException("Customize Librarian closed while the changes were being made; the ones made before it closed were dropped with it.");
            }
        }

        private static int PresetNameId(string name)
        {
            LibrariansNameXmlList names = Singleton<LibrariansNameXmlList>.Instance;
            for (int i = 0; i < names.Count(); i++)
            {
                if (names.GetName(i) == name)
                {
                    return i;
                }
            }
            return -1;
        }

        private static bool LineChanges(CustomizingSavedData data, DialogType type, string text)
        {
            BattleDialog preset = Customization.PresetLine(type, text);
            if (preset != null)
            {
                return data.ScriptData.GetDialogData(type)?.xmlData?.dialogID != preset.dialogID;
            }
            return data.ScriptData.GetDialogText(type) != (string.IsNullOrEmpty(text) ? "···" : text);
        }

        private static bool SameColor(Color a, Color b)
        {
            return ColorUtility.ToHtmlStringRGB(a) == ColorUtility.ToHtmlStringRGB(b);
        }
    }
}

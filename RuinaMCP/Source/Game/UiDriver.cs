using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using RuinaMCP.Mcp;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The generic UI layer: lists what is on screen and clicks it the way a mouse would. This is what makes every
    /// screen reachable (title, library menus, result screens, popups, ending), including screens that have no
    /// dedicated tool.
    ///
    /// "Clickable" uses the same test a real click would: an element counts only if an EventSystem raycast at a
    /// point inside it lands on it, or on a child of it, and the click handler that raycast resolves to is the
    /// element itself. So elements hidden behind a popup, on a disabled canvas or faded out aren't listed.
    /// Clicks go through ExecuteEvents (enter, down, up, click), which is what StandaloneInputModule does with a
    /// real mouse. Nothing moves the OS cursor. Main thread only.
    /// </summary>
    internal static class UiDriver
    {
        private const int MaxLabelLength = 120;
        private const int MaxTexts = 200;

        // The element currently "under the mouse" from our point of view, so a later hover/click can send it exit.
        private static GameObject _hovered;

        public sealed class Element
        {
            public GameObject Go;
            public Vector2 ClickPoint; // Unity screen space (origin bottom-left)
            public Rect ScreenRect;    // Unity screen space
            public RaycastResult Hit;
            public string Component;
        }

        public static JsonObject DescribeScreen(bool includeTexts)
        {
            var screen = new JsonObject
            {
                { "width", Screen.width },
                { "height", Screen.height },
                { "coordinates", "pixels, origin top-left, of the full-resolution screen (take_screenshot is scaled; it reports the factor)" },
            };
            var elements = new List<object>();
            foreach (Element e in FindClickable())
            {
                elements.Add(ElementJson(e));
            }
            screen["clickable"] = elements;
            if (includeTexts)
            {
                screen["texts"] = VisibleTexts();
            }
            return screen;
        }

        private static JsonObject ElementJson(Element e)
        {
            Rect r = ToTopLeft(e.ScreenRect);
            var j = new JsonObject
            {
                { "id", GameAccess.HandleOf(e.Go) },
                { "label", Label(e.Go) },
                { "component", e.Component },
                { "name", PathOf(e.Go) },
                { "x", (int)r.x },
                { "y", (int)r.y },
                { "w", (int)r.width },
                { "h", (int)r.height },
            };
            Selectable sel = e.Go.GetComponent<Selectable>();
            if (sel != null && !sel.IsInteractable())
            {
                // Still raycast-clickable (its EventTrigger runs), but the game shows it as disabled.
                j["disabled"] = true;
            }
            Toggle toggle = e.Go.GetComponent<Toggle>();
            if (toggle != null)
            {
                j["checked"] = toggle.isOn;
            }
            else if (FilterToggleState(e.Go) is bool on)
            {
                j["checked"] = on;
            }
            Slider slider = SliderOf(e.Go, out bool percent);
            if (slider != null)
            {
                j["slider"] = percent
                    ? new JsonObject { { "value", Mathf.RoundToInt(slider.value * 100f) }, { "min", 0 }, { "max", 100 } }
                    : new JsonObject { { "value", slider.value }, { "min", slider.minValue }, { "max", slider.maxValue } };
            }
            if (TryInputText(e.Go, out string text))
            {
                j["text_input"] = text;
            }
            return j;
        }

        /// <summary>
        /// The library's filter buttons (rarity, cost, chapter, passive filters) are the game's own toggles, not
        /// Unity's: their on/off state lives in these components.
        /// </summary>
        private static bool? FilterToggleState(GameObject go)
        {
            UI.UIFilterSlot filter = go.GetComponentInParent<UI.UIFilterSlot>();
            if (filter != null && filter.toggle_object != null)
            {
                return filter.toggle_object.isOn;
            }
            UI.UIStoryGradeFilterSlot grade = go.GetComponentInParent<UI.UIStoryGradeFilterSlot>();
            if (grade != null)
            {
                return grade.IsOn;
            }
            UI.UIPassiveDetailFilterSlot passive = go.GetComponentInParent<UI.UIPassiveDetailFilterSlot>();
            if (passive != null)
            {
                return passive.IsOn;
            }
            UI.UICustomSelectableToggle custom = go.GetComponentInParent<UI.UICustomSelectableToggle>();
            if (custom != null)
            {
                return custom.IsOn;
            }
            return null;
        }

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIOptionSoundBar, Slider> SoundBarSlider =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIOptionSoundBar, Slider>("slider");

        /// <summary>
        /// The slider an element drives: its own, the Options window's volume bar it belongs to (shown and set in
        /// percent, as the bar's number reads), or the only one inside it.
        /// </summary>
        private static Slider SliderOf(GameObject go, out bool percent)
        {
            UI.UIOptionSoundBar bar = go.GetComponentInParent<UI.UIOptionSoundBar>();
            percent = bar != null;
            if (bar != null)
            {
                return SoundBarSlider(bar);
            }
            Slider own = go.GetComponent<Slider>();
            if (own != null)
            {
                return own;
            }
            Slider[] inside = go.GetComponentsInChildren<Slider>(false);
            return inside.Length == 1 ? inside[0] : null;
        }

        private static Component InputOf(GameObject go)
        {
            Component c = (Component)go.GetComponent<TMP_InputField>() ?? go.GetComponent<InputField>();
            if (c != null)
            {
                return c;
            }
            TMP_InputField[] tmps = go.GetComponentsInChildren<TMP_InputField>(false);
            InputField[] olds = go.GetComponentsInChildren<InputField>(false);
            if (tmps.Length + olds.Length != 1)
            {
                return null;
            }
            return tmps.Length == 1 ? (Component)tmps[0] : olds[0];
        }

        private static bool TryInputText(GameObject go, out string text)
        {
            Component c = InputOf(go);
            text = c is TMP_InputField t ? t.text : c is InputField f ? f.text : null;
            return c != null;
        }

        /// <summary>Sets a slider as dragging it would: the game's value-changed handlers run.</summary>
        public static JsonObject SetValue(int id, double value)
        {
            Element e = FindById(id);
            Slider slider = SliderOf(e.Go, out bool percent) ?? throw new ToolException("Element " + id + " has no slider.");
            if (!slider.IsInteractable())
            {
                throw new ToolException("This slider is disabled.");
            }
            float v = percent ? (float)value / 100f : (float)value;
            float min = slider.minValue;
            float max = slider.maxValue;
            if (v < min - 1e-4f || v > max + 1e-4f)
            {
                throw new ToolException("value must be between " + (percent ? "0 and 100" : min + " and " + max) + ".");
            }
            slider.value = slider.wholeNumbers ? Mathf.Round(v) : v;
            return new JsonObject
            {
                { "label", Label(e.Go) },
                { "value", percent ? (object)Mathf.RoundToInt(slider.value * 100f) : slider.value },
            };
        }

        /// <summary>
        /// Types into a text field as a player would: the text replaces the field's content and the field's own
        /// change and end-of-edit handlers run; submit also runs what Enter does.
        /// </summary>
        public static JsonObject TypeText(int id, string text, bool submit)
        {
            Element e = FindById(id);
            Component c = InputOf(e.Go) ?? throw new ToolException("Element " + id + " isn't a text field.");
            if (c is TMP_InputField t)
            {
                if (!t.interactable || t.readOnly)
                {
                    throw new ToolException("This text field doesn't take input now.");
                }
                t.text = text;
                t.onEndEdit.Invoke(t.text);
                if (submit)
                {
                    t.onSubmit.Invoke(t.text);
                }
                return new JsonObject { { "label", Label(e.Go) }, { "text", t.text } };
            }
            InputField f = (InputField)c;
            if (!f.interactable || f.readOnly)
            {
                throw new ToolException("This text field doesn't take input now.");
            }
            f.text = text;
            f.onEndEdit.Invoke(f.text);
            return new JsonObject { { "label", Label(e.Go) }, { "text", f.text } };
        }

        /// <summary>Every element a left click would reach right now, top-to-bottom, left-to-right.</summary>
        public static List<Element> FindClickable()
        {
            var result = new List<Element>();
            EventSystem es = EventSystem.current;
            if (es == null)
            {
                return result;
            }
            var candidates = new HashSet<GameObject>();
            foreach (MonoBehaviour mb in SceneObjects.All<MonoBehaviour>())
            {
                if (mb == null || !mb.isActiveAndEnabled)
                {
                    continue;
                }
                if (IsClickHandler(mb))
                {
                    candidates.Add(mb.gameObject);
                }
            }

            var hits = new List<RaycastResult>();
            var screenRect = new Rect(0, 0, Screen.width, Screen.height);
            foreach (GameObject go in candidates)
            {
                if (!(go.transform is RectTransform rt) || !TryScreenRect(rt, out Rect rect) || !GroupsVisible(go.transform))
                {
                    continue;
                }
                Rect visible = Intersect(rect, screenRect);
                if (visible.width < 2 || visible.height < 2)
                {
                    continue;
                }
                foreach (Vector2 p in SamplePoints(visible))
                {
                    if (TryHit(es, p, hits, out RaycastResult hit) && ResolveHandler(hit.gameObject) == go)
                    {
                        result.Add(new Element { Go = go, ClickPoint = p, ScreenRect = visible, Hit = hit, Component = HandlerName(go) });
                        break;
                    }
                }
            }
            result.Sort((a, b) =>
            {
                int byRow = Mathf.RoundToInt(b.ScreenRect.center.y / 20f).CompareTo(Mathf.RoundToInt(a.ScreenRect.center.y / 20f));
                return byRow != 0 ? byRow : a.ScreenRect.center.x.CompareTo(b.ScreenRect.center.x);
            });
            return result;
        }

        public static Element FindById(int id)
        {
            foreach (Element e in FindClickable())
            {
                if (GameAccess.HandleOf(e.Go) == id)
                {
                    return e;
                }
            }
            throw new ToolException("No clickable element with id " + id + " on screen now (it may be hidden, covered or gone). Call get_screen again.");
        }

        /// <summary>A left click at a screen point (top-left origin), whatever is there.</summary>
        public static JsonObject ClickAt(int x, int y)
        {
            EventSystem es = RequireEventSystem();
            var p = new Vector2(x, Screen.height - y);
            if (!TryHit(es, p, new List<RaycastResult>(), out RaycastResult hit))
            {
                throw new ToolException("Nothing clickable at (" + x + ", " + y + ").");
            }
            GameObject handler = ResolveHandler(hit.gameObject);
            if (handler == null)
            {
                throw new ToolException("The UI at (" + x + ", " + y + ") is '" + PathOf(hit.gameObject) + "', which does not react to clicks.");
            }
            // Read the label first: a click often closes or fades out what it clicked.
            var result = new JsonObject { { "clicked", PathOf(handler) }, { "label", Label(handler) } };
            Click(handler, p, hit);
            return result;
        }

        public static JsonObject ClickElement(int id)
        {
            Element e = FindById(id);
            var result = new JsonObject { { "clicked", PathOf(e.Go) }, { "label", Label(e.Go) } };
            Click(e.Go, e.ClickPoint, e.Hit);
            return result;
        }

        public static void Hover(int id)
        {
            Element e = FindById(id);
            EnterHover(e.Go, MakePointer(e.ClickPoint, e.Hit));
        }

        public static void Scroll(int id, float amount)
        {
            Element e = FindById(id);
            PointerEventData ped = MakePointer(e.ClickPoint, e.Hit);
            ped.scrollDelta = new Vector2(0, amount);
            EnterHover(e.Go, ped);
            GameObject target = ExecuteEvents.ExecuteHierarchy(e.Hit.gameObject, ped, ExecuteEvents.scrollHandler);
            if (target == null)
            {
                throw new ToolException("Nothing under element " + id + " scrolls.");
            }
        }

        private static void Click(GameObject go, Vector2 point, RaycastResult hit)
        {
            PointerEventData ped = MakePointer(point, hit);
            EnterHover(go, ped);

            // Same order and bookkeeping as PointerInputModule/StandaloneInputModule.ProcessMousePress.
            ped.eligibleForClick = true;
            ped.delta = Vector2.zero;
            ped.dragging = false;
            ped.useDragThreshold = true;
            ped.pressPosition = ped.position;
            ped.pointerPressRaycast = hit;
            GameObject pressed = ExecuteEvents.ExecuteHierarchy(hit.gameObject, ped, ExecuteEvents.pointerDownHandler);
            GameObject clickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit.gameObject);
            if (pressed == null)
            {
                pressed = clickHandler;
            }
            ped.pointerPress = pressed;
            ped.rawPointerPress = hit.gameObject;
            ped.clickTime = Time.unscaledTime;
            ped.clickCount = 1;

            if (pressed != null)
            {
                ExecuteEvents.Execute(pressed, ped, ExecuteEvents.pointerUpHandler);
            }
            if (clickHandler != null && (clickHandler == pressed || pressed == null))
            {
                ExecuteEvents.Execute(clickHandler, ped, ExecuteEvents.pointerClickHandler);
            }
            else if (clickHandler == null)
            {
                // Some controls act on Submit only (pad/keyboard confirm).
                ExecuteEvents.ExecuteHierarchy(hit.gameObject, ped, ExecuteEvents.submitHandler);
            }
            ped.eligibleForClick = false;
            ped.pointerPress = null;
            ped.rawPointerPress = null;
        }

        private static void EnterHover(GameObject go, PointerEventData ped)
        {
            if (_hovered == go)
            {
                return;
            }
            if (_hovered != null)
            {
                ExecuteEvents.ExecuteHierarchy(_hovered, ped, ExecuteEvents.pointerExitHandler);
            }
            _hovered = go;
            ped.pointerEnter = go;
            // Unity sends enter to the object and each parent up to the common ancestor; parents don't react in practice.
            ExecuteEvents.ExecuteHierarchy(go, ped, ExecuteEvents.pointerEnterHandler);
        }

        private static PointerEventData MakePointer(Vector2 point, RaycastResult hit)
        {
            return new PointerEventData(RequireEventSystem())
            {
                position = point,
                button = PointerEventData.InputButton.Left,
                pointerCurrentRaycast = hit,
            };
        }

        private static EventSystem RequireEventSystem()
        {
            EventSystem es = EventSystem.current;
            if (es == null)
            {
                throw new ToolException("No UI EventSystem is active (loading?).");
            }
            return es;
        }

        private static bool IsClickHandler(MonoBehaviour mb)
        {
            if (mb is EventTrigger trigger)
            {
                if (trigger.triggers == null)
                {
                    return false;
                }
                foreach (EventTrigger.Entry entry in trigger.triggers)
                {
                    if (entry.eventID == EventTriggerType.PointerClick || entry.eventID == EventTriggerType.PointerDown
                        || entry.eventID == EventTriggerType.PointerUp || entry.eventID == EventTriggerType.Submit)
                    {
                        return true;
                    }
                }
                return false;
            }
            if (mb is Selectable && !(mb is Button) && !(mb is Toggle) && !(mb is IPointerClickHandler))
            {
                // A bare Selectable only takes focus; it acts if something else on the object handles the click.
                return false;
            }
            return mb is IPointerClickHandler || mb is IPointerDownHandler || mb is ISubmitHandler;
        }

        private static GameObject ResolveHandler(GameObject hit)
        {
            Transform t = hit.transform;
            while (t != null)
            {
                foreach (MonoBehaviour mb in t.GetComponents<MonoBehaviour>())
                {
                    if (mb != null && mb.isActiveAndEnabled && IsClickHandler(mb))
                    {
                        return t.gameObject;
                    }
                }
                t = t.parent;
            }
            return null;
        }

        private static string HandlerName(GameObject go)
        {
            // The most specific game component is the most informative ("UIInvitationBookSlot" beats "EventTrigger").
            string fallback = null;
            foreach (MonoBehaviour mb in go.GetComponents<MonoBehaviour>())
            {
                if (mb == null)
                {
                    continue;
                }
                string ns = mb.GetType().Namespace ?? "";
                if (!ns.StartsWith("UnityEngine", StringComparison.Ordinal) && !ns.StartsWith("TMPro", StringComparison.Ordinal))
                {
                    return mb.GetType().Name;
                }
                if (fallback == null && IsClickHandler(mb))
                {
                    fallback = mb.GetType().Name;
                }
            }
            return fallback ?? "?";
        }

        private static bool TryHit(EventSystem es, Vector2 p, List<RaycastResult> hits, out RaycastResult hit)
        {
            hits.Clear();
            es.RaycastAll(new PointerEventData(es) { position = p }, hits);
            if (hits.Count == 0)
            {
                hit = default;
                return false;
            }
            hit = hits[0];
            return hit.gameObject != null;
        }

        private static IEnumerable<Vector2> SamplePoints(Rect r)
        {
            yield return r.center;
            yield return new Vector2(r.xMin + r.width * 0.25f, r.yMin + r.height * 0.5f);
            yield return new Vector2(r.xMin + r.width * 0.75f, r.yMin + r.height * 0.5f);
            yield return new Vector2(r.xMin + r.width * 0.5f, r.yMin + r.height * 0.25f);
            yield return new Vector2(r.xMin + r.width * 0.5f, r.yMin + r.height * 0.75f);
        }

        private static readonly Vector3[] Corners = new Vector3[4];

        private static bool TryScreenRect(RectTransform rt, out Rect rect)
        {
            rect = default;
            Canvas canvas = rt.GetComponentInParent<Canvas>();
            if (canvas == null || !canvas.isActiveAndEnabled)
            {
                return false;
            }
            Canvas root = canvas.rootCanvas;
            Camera cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : (root.worldCamera != null ? root.worldCamera : Camera.main);
            rt.GetWorldCorners(Corners);
            float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
            foreach (Vector3 c in Corners)
            {
                Vector2 s = RectTransformUtility.WorldToScreenPoint(cam, c);
                xMin = Mathf.Min(xMin, s.x);
                yMin = Mathf.Min(yMin, s.y);
                xMax = Mathf.Max(xMax, s.x);
                yMax = Mathf.Max(yMax, s.y);
            }
            rect = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            return true;
        }

        private static Rect Intersect(Rect a, Rect b)
        {
            float xMin = Mathf.Max(a.xMin, b.xMin), yMin = Mathf.Max(a.yMin, b.yMin);
            float xMax = Mathf.Min(a.xMax, b.xMax), yMax = Mathf.Min(a.yMax, b.yMax);
            return xMax <= xMin || yMax <= yMin ? new Rect(0, 0, 0, 0) : Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }

        private static Rect ToTopLeft(Rect r)
        {
            return new Rect(r.xMin, Screen.height - r.yMax, r.width, r.height);
        }

        /// <summary>Text drawn inside the element, else its object name.</summary>
        public static string Label(GameObject go)
        {
            string s = BattleProfileLabel(go) ?? BattleElementLabel(go) ?? DeleteButtonLabel(go) ?? SoundBarLabel(go) ?? KeyPageCardButtonLabel(go) ?? DropdownLabel(go) ?? StoryVoiceLabel(go) ?? BookSlotLabel(go) ?? BattleSymbolLabel(go) ?? ProgressLabel(go) ?? TextUnder(go, int.MaxValue);
            if (s.Length == 0 && go.transform.parent != null)
            {
                // Many tabs and list buttons are a bare hit target whose text is a sibling (for example
                // "[TextButton]Button/[Xbox]SelectableTarget" or "[TMP]TabName/[Target]"). Take the parent's text,
                // but only when nothing else under the parent takes clicks: otherwise the text may belong to another
                // button (Reset and Random once borrowed "Complete | Cancel").
                GameObject parent = go.transform.parent.gameObject;
                if (OnlyHandlerUnder(parent, go))
                {
                    s = TextUnder(parent, 3);
                }
            }
            if (s.Length == 0)
            {
                s = ShortcutLabel(go) ?? IconLabel(go);
            }
            if (s.Length == 0 || IsBackdrop(go, s))
            {
                s = ObjectNameLabel(go);
            }
            string floor = FloorContext(go);
            if (floor != null && !s.StartsWith(floor, StringComparison.Ordinal))
            {
                s = floor + " | " + s;
            }
            if (s.Length > MaxLabelLength)
            {
                s = s.Substring(0, MaxLabelLength) + "...";
            }
            return s;
        }

        /// <summary>
        /// Controls whose own text says too little: an Invitation episode icon reads only its numeral ("I"), a
        /// floor's level-up "!" carries the floor's name, and the full-screen announcement and tutorial panels have
        /// only object names ("Frames").
        /// </summary>
        private static string ProgressLabel(GameObject go)
        {
            UI.UIStoryProgressIconSlot storyIcon = go.GetComponentInParent<UI.UIStoryProgressIconSlot>();
            if (storyIcon != null && storyIcon.IconLevels != null)
            {
                for (int i = 0; i < storyIcon.IconLevels.Length; i++)
                {
                    GameObject root = storyIcon.IconLevels[i].root;
                    if (root != null && IsUnder(go, root.transform))
                    {
                        string numeral = TextUnder(root, 1);
                        string reception = storyIcon._storyData != null && i < storyIcon._storyData.Count && storyIcon._storyData[i]?.invitationInfo != null
                            ? Library.ShownReceptionName(storyIcon._storyData[i]) : null;
                        return "Episode" + (numeral.Length > 0 ? " " + numeral : "") + (reception != null ? " | " + reception : "");
                    }
                }
            }
            UI.UISephirahFloor floor = go.GetComponentInParent<UI.UISephirahFloor>();
            // The icons are Animators; read as Components, which needs no reference to the animation module.
            Component levelUp = floor != null ? Traverse.Create(floor).Field("LevelUpIcon").GetValue<Component>() : null;
            Component leftLevelUp = floor != null ? Traverse.Create(floor).Field("imgLeftLevelUpIcon").GetValue<Component>() : null;
            if (floor != null && ((levelUp != null && IsUnder(go, levelUp.transform)) || (leftLevelUp != null && IsUnder(go, leftLevelUp.transform))))
            {
                return "Level up floor | " + FloorLabel(floor.sephirah) + " | starts its Realization (abnormality) battle";
            }
            // The speech icon a floor shows when one of its Small Stories waits (and Keter's on the left): it plays it.
            Component talk = floor != null ? Traverse.Create(floor).Field("img_talkStoryIcon").GetValue<Component>() : null;
            Component leftTalk = floor != null ? Traverse.Create(floor).Field("img_lefttalkStoryIcon").GetValue<Component>() : null;
            if (floor != null && ((talk != null && IsUnder(go, talk.transform)) || (leftTalk != null && IsUnder(go, leftTalk.transform))))
            {
                return FloorLabel(floor.sephirah) + " | Small Story";
            }
            // The Reverberation Ensemble's battle icon (and Keter's on the left): it asks to begin that floor's battle.
            Component ensemble = floor != null ? Traverse.Create(floor).Field("img_BattleTheBlueReverberation").GetValue<Component>() : null;
            Component leftEnsemble = floor != null ? Traverse.Create(floor).Field("img_leftBattleTheBlueReverberation").GetValue<Component>() : null;
            if (floor != null && ((ensemble != null && IsUnder(go, ensemble.transform)) || (leftEnsemble != null && IsUnder(go, leftEnsemble.transform))))
            {
                return "Start Ensemble battle | " + FloorLabel(floor.sephirah);
            }
            string announcement = Announcements.LabelFor(go);
            if (announcement != null)
            {
                return announcement;
            }
            UI.UITutorialAutoAlarmTemplate tutorial = go.GetComponentInParent<UI.UITutorialAutoAlarmTemplate>();
            if (tutorial != null && go == tutorial.gameObject)
            {
                return "Tutorial panel | click (or continue_tutorial) for its next step";
            }
            return null;
        }

        /// <summary>
        /// A panel that fills the screen and takes clicks (the Credenza's StoryArchives panel): its text is every
        /// text in the panel joined, which names nothing, so it's named from its object.
        /// </summary>
        private static bool IsBackdrop(GameObject go, string textLabel)
        {
            if (!(go.transform is RectTransform rt) || !TryScreenRect(rt, out Rect rect))
            {
                return false;
            }
            bool fillsScreen = rect.width * rect.height >= 0.8f * Screen.width * Screen.height;
            int texts = textLabel.Split(new[] { " | " }, StringSplitOptions.None).Length;
            return fillsScreen && texts > 6;
        }

        /// <summary>
        /// The floor a Credenza entry belongs to, for entries that read the same on every floor: the patron stories'
        /// "Episode | I" (UIReviewStorySephirahSlot) and the rematches' "Realization" (UICreatureRebattleNumberSlot).
        /// </summary>
        private static string FloorContext(GameObject go)
        {
            UI.UIReviewStorySephirahSlot patron = go.GetComponentInParent<UI.UIReviewStorySephirahSlot>();
            if (patron != null)
            {
                return FloorLabel(patron.sephirah);
            }
            UI.UICreatureRebattleNumberSlot rematch = go.GetComponentInParent<UI.UICreatureRebattleNumberSlot>();
            if (rematch != null)
            {
                return FloorLabel(rematch.sephirah);
            }
            return null;
        }

        /// <summary>
        /// The last resort: the object's name in words, or its parent's for a bare hit target ("[Xbox]SelectableTarget"
        /// under "[Prefab]AddedBookList" reads "Added Book List"). The prefab names are the game's own and usually say
        /// what the area is, which beats an empty label.
        /// </summary>
        private static string ObjectNameLabel(GameObject go)
        {
            Transform t = go.transform;
            // Unity's "(Clone)" on instantiated prefabs says nothing.
            string bare = BareName(t).Replace("(Clone)", "");
            if ((bare == "SelectableTarget" || bare == "Target") && t.parent != null)
            {
                bare = BareName(t.parent).Replace("(Clone)", "");
            }
            var words = new StringBuilder();
            for (int i = 0; i < bare.Length; i++)
            {
                char c = bare[i];
                if (c == '_' || c == ' ')
                {
                    if (words.Length > 0 && words[words.Length - 1] != ' ')
                    {
                        words.Append(' ');
                    }
                    continue;
                }
                bool boundary = i > 0 && char.IsUpper(c) && (char.IsLower(bare[i - 1]) || (i + 1 < bare.Length && char.IsLower(bare[i + 1]) && char.IsUpper(bare[i - 1])));
                if (boundary && words.Length > 0 && words[words.Length - 1] != ' ')
                {
                    words.Append(' ');
                }
                words.Append(c);
            }
            string label = words.ToString().Trim();
            // Unity's "(1)" duplicate suffixes say nothing.
            int dup = label.IndexOf(" (", StringComparison.Ordinal);
            if (dup > 0 && label.EndsWith(")", StringComparison.Ordinal))
            {
                label = label.Substring(0, dup);
            }
            return label;
        }

        /// <summary>
        /// Battle elements with no text of their own: speed dice and unit bodies, named from the unit (with the ids
        /// the battle state uses), and the shortcut toggles, named by the tooltip the game shows on hover.
        /// </summary>
        private static string BattleElementLabel(GameObject go)
        {
            LOR_BattleUnit_UI.SpeedDiceUI die = go.GetComponentInParent<LOR_BattleUnit_UI.SpeedDiceUI>();
            if (die != null && die.view != null && die.view.model != null)
            {
                BattleUnitModel unit = die.view.model;
                return "Speed die | " + StateReader.Clean(unit.UnitData.unitData.name) + " | id " + unit.id + " | die " + die.OrderOfDice;
            }
            BattleUnitInteractor body = go.GetComponentInParent<BattleUnitInteractor>();
            if (body != null && body.view != null && body.view.model != null)
            {
                BattleUnitModel unit = body.view.model;
                return "Unit | " + StateReader.Clean(unit.UnitData.unitData.name) + " | id " + unit.id;
            }
            if (go.GetComponentInParent<BattleEmotionInfo_CenterBtn>() != null)
            {
                // The emblem calls StageController.CheckInput, as roll_speed_dice / start_combat do; it takes clicks
                // only in these phases (BattleEmotionInfo_CenterBtn.CheckBtnState).
                StageController.StagePhase phase = Singleton<StageController>.Instance.Phase;
                if (phase == StageController.StagePhase.RoundStartPhase_UI || phase == StageController.StagePhase.RoundStartPhase_System)
                {
                    return "Proceed | roll speed dice";
                }
                if (phase == StageController.StagePhase.ApplyLibrarianCardPhase)
                {
                    return "Proceed | start combat";
                }
                return "Proceed | inactive now";
            }
            return null;
        }

        /// <summary>
        /// A battle button with no text of its own (the target toggles, Unequip All): the first line of the tooltip
        /// the game shows on hover, with its keyboard shortcut.
        /// </summary>
        private static string ShortcutLabel(GameObject go)
        {
            BattleShortcutTooltipLoader shortcut = go.GetComponentInParent<BattleShortcutTooltipLoader>();
            int key = shortcut != null ? ShortcutKey(shortcut) : -1;
            if (key < 0 || key >= ShortcutTooltips.Length)
            {
                return null;
            }
            // BattleShortcutTooltipLoader.DisplayToolTip's table: tooltip text id and keyboard shortcut.
            string text = TextDataModel.GetText(ShortcutTooltips[key][0]) ?? "";
            int newline = text.IndexOf('\n');
            text = StateReader.Clean(newline >= 0 ? text.Substring(0, newline) : text);
            string keyName = ShortcutTooltips[key][1];
            return text + (keyName.Length > 0 ? " (key " + keyName + ")" : "");
        }

        private static readonly string[][] ShortcutTooltips =
        {
            new[] { "ui_newtooltip_battle_14", "Q" },
            new[] { "ui_newtooltip_battle_15", "1" },
            new[] { "ui_newtooltip_battle_16", "2" },
            new[] { "ui_newtooltip_battle_17", "3" },
            new[] { "ui_newtooltip_battle_13", "" },
            new[] { "ui_newtooltip_battle_12", "" },
            new[] { "ui_newtooltip_battle_18", "P" },
            new[] { "ui_newtooltip_battle_19", "Back Space" },
        };

        private static readonly HarmonyLib.AccessTools.FieldRef<BattleShortcutTooltipLoader, int> ShortcutKey =
            HarmonyLib.AccessTools.FieldRefAccess<BattleShortcutTooltipLoader, int>("key");

        /// <summary>
        /// A unit's profile in battle: its texts are the name, a static "O" drawn as the emotion coin and the HP, so
        /// it's named from the unit instead, with the id the battle state uses.
        /// </summary>
        private static string BattleProfileLabel(GameObject go)
        {
            BattleCharacterProfile.BattleCharacterProfileUI profile = go.GetComponentInParent<BattleCharacterProfile.BattleCharacterProfileUI>();
            BattleUnitModel unit = profile != null ? profile.UnitModel : null;
            if (unit == null)
            {
                return null;
            }
            // Each profile takes clicks twice: the profile and the dialogue bubble beside it.
            bool bubble = go.name.IndexOf("Dialog", StringComparison.OrdinalIgnoreCase) >= 0;
            return (bubble ? "Dialogue | " : "") + StateReader.Clean(unit.UnitData.unitData.name) + " | id " + unit.id + " | HP " + (int)unit.hp;
        }

        /// <summary>
        /// A name for icon-only buttons whose meaning the game draws as art: the title buttons (named only while
        /// hovered) and the library's floor icons, named as get_library names floors. A floor that isn't open is
        /// drawn dark, so it stays unnamed.
        /// </summary>
        private static bool SlotDisabled(UI.UIBookSlot slot)
        {
            return Traverse.Create(slot).Field("isDisabled").GetValue<bool>();
        }

        private static string IconLabel(GameObject go)
        {
            // First: these buttons sit inside cards (a key page card) that are labeled as a whole below.
            string named = NamedButtonLabel(go);
            if (named != null)
            {
                return named;
            }
            UI.Title.UITitleButtonSlot_Ruin titleButton = go.GetComponentInParent<UI.Title.UITitleButtonSlot_Ruin>();
            if (titleButton != null)
            {
                return Flow.TitleButtonLabel(titleButton.type);
            }
            UI.UISephirahSelectionButton selection = go.GetComponentInParent<UI.UISephirahSelectionButton>();
            if (selection != null)
            {
                return FloorLabel(selection.Sephirah);
            }
            UI.UISephirahFloor floor = go.GetComponentInParent<UI.UISephirahFloor>();
            if (floor != null)
            {
                return FloorLabel(floor.sephirah);
            }
            // Reception setup: the floor buttons on the tree, and each librarian slot's participation toggle.
            UI.UISephirahButton setupFloor = go.GetComponentInParent<UI.UISephirahButton>();
            if (setupFloor != null)
            {
                return FloorLabel(setupFloor.sephirahType);
            }
            UI.UICharacterSlot slot = go.GetComponentInParent<UI.UICharacterSlot>();
            if (slot != null && slot._unitData != null)
            {
                return slot._unitData.name;
            }
            // A key page card in a key page list: the name is drawn on it among several other texts.
            UI.UIOriginEquipPageSlot keyPage = go.GetComponentInParent<UI.UIOriginEquipPageSlot>();
            if (keyPage != null)
            {
                // An empty list (My Favorites with nothing bookmarked) shows one placeholder card with no page.
                return keyPage.BookDataModel != null ? StateReader.Clean(keyPage.BookDataModel.GetName()) : "empty list";
            }
            // A battle symbol slot of the Librarian Info tab: the slot name and the symbol in it.
            UI.UIGiftPreviewSlot gift = go.GetComponentInParent<UI.UIGiftPreviewSlot>();
            if (gift != null)
            {
                GiftModel equipped = GiftInSlot(gift);
                return BattleSymbols.SlotName(gift.GiftPartType) + " | " + (equipped != null ? StateReader.Clean(equipped.GetName()) : "empty");
            }
            // Filter buttons drawn as icons: the cost filter's numbers and the chapter (grade) filter.
            UI.UICostFilterSlot cost = go.GetComponentInParent<UI.UICostFilterSlot>();
            if (cost != null)
            {
                // The highest cost filter reads "4+" on screen (drawn, not text).
                int highest = cost.cost;
                Transform panel = cost.transform.parent != null ? cost.transform.parent : cost.transform;
                foreach (UI.UICostFilterSlot other in panel.GetComponentsInChildren<UI.UICostFilterSlot>(true))
                {
                    highest = Math.Max(highest, other.cost);
                }
                return "Cost " + cost.cost + (cost.cost == highest ? "+" : "");
            }
            UI.UIStoryGradeFilterSlot chapter = go.GetComponentInParent<UI.UIStoryGradeFilterSlot>();
            if (chapter != null)
            {
                return "Chapter " + (int)chapter.Grade;
            }
            // An Invitation timeline icon: the receptions it holds, named as get_receptions names them.
            UI.UIStoryProgressIconSlot storyIcon = go.GetComponentInParent<UI.UIStoryProgressIconSlot>();
            if (storyIcon != null)
            {
                if (storyIcon.currentStory == UI.UIStoryLine.None)
                {
                    // A chapter's bar: it opens the chapter's story panel (Recall Story). Its name is the text on it.
                    string chapterName = TextUnder(storyIcon.gameObject, 1);
                    return "Chapter story" + (chapterName.Length > 0 ? " | " + chapterName : "");
                }
                List<string> receptions = Library.TimelineIconReceptions(storyIcon);
                return "Timeline | " + (receptions.Count > 0 ? string.Join(", ", receptions) : storyIcon.currentStory.ToString());
            }
            // An empty deck shows its first slot as a blank card; clicking it only plays the "locked" sound.
            UI.UIEquipDeckCardSlot deckSlot = go.GetComponentInParent<UI.UIEquipDeckCardSlot>();
            if (deckSlot != null && deckSlot.CardModel == null)
            {
                return "Empty deck slot";
            }
            // A saved deck list row: its name, or the slot number for an empty slot.
            UI.UIDeckSlot deck = go.GetComponentInParent<UI.UIDeckSlot>();
            if (deck != null && deck.GetDeckSlot() != null)
            {
                return DeckSlotName(deck);
            }
            return "";
        }

        // Icon-only buttons the game names only in its object names (story screen controls, the key page card's
        // buttons, the librarian's unequip X). Matched on the element or its parent, case-insensitively.
        private static readonly string[][] ButtonNames =
        {
            new[] { "AutoButton", "Auto play" },
            new[] { "DialogButton", "Conversation log" },
            new[] { "FastButton", "Fast forward" },
            new[] { "BookMark", "Bookmark" },
            new[] { "EmptyDeck", "Empty deck" },
            new[] { "ReleaseToggle", "Unequip key page" },
            new[] { "PassiveSuccession", "Attribute passives" },
        };

        // Customize Librarian's buttons, named only by their objects.
        private static readonly string[] CustomizeButtons = { "Reset", "Random", "Shuffle" };

        /// <summary>
        /// An object's name without the "[Button]" / "[Rect]" style prefixes the game's prefabs carry, so
        /// "[Button]Reset" compares as "Reset".
        /// </summary>
        private static string BareName(Transform t)
        {
            string name = t.name;
            while (name.StartsWith("[", StringComparison.Ordinal) && name.IndexOf(']') > 0)
            {
                name = name.Substring(name.IndexOf(']') + 1);
            }
            return name;
        }

        private static string NamedButtonLabel(GameObject go)
        {
            // The library's left menu, collapsed: its items keep their (hidden) title text.
            for (Transform t = go.transform; t != null; t = t.parent)
            {
                if (BareName(t).StartsWith("MenuItem_", StringComparison.Ordinal))
                {
                    foreach (TMP_Text text in t.GetComponentsInChildren<TMP_Text>(true))
                    {
                        string s = StateReader.Clean(text.text);
                        if (s.Length > 0)
                        {
                            return s;
                        }
                    }
                    foreach (Text text in t.GetComponentsInChildren<Text>(true))
                    {
                        string s = StateReader.Clean(text.text);
                        if (s.Length > 0)
                        {
                            return s;
                        }
                    }
                    return BareName(t).Substring("MenuItem_".Length);
                }
            }
            string panelLabel = LibrarianPanelLabel(go);
            if (panelLabel != null)
            {
                return panelLabel;
            }
            foreach (Transform t in new[] { go.transform, go.transform.parent })
            {
                if (t == null)
                {
                    continue;
                }
                string bare = BareName(t);
                if (t.GetComponentInParent<UI.UICustomizePopup>() != null && System.Array.IndexOf(CustomizeButtons, bare) >= 0)
                {
                    return bare;
                }
                // The key page card's Passive and Release buttons: names too generic to match as parts.
                if (t.GetComponentInParent<UI.UIInvenEquipPageSlot>() != null)
                {
                    if (bare == "Passive")
                    {
                        return "Attribute passives";
                    }
                    if (bare == "Release")
                    {
                        return "Release passives";
                    }
                }
                foreach (string[] pair in ButtonNames)
                {
                    if (t.name.IndexOf(pair[0], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return pair[1];
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// The librarian screens' hit areas named only by their objects: the right panel's key page summary, passive
        /// list and deck preview (each opens its tab or window), and the lists' scroll and page arrows.
        /// </summary>
        private static string LibrarianPanelLabel(GameObject go)
        {
            Transform parent = go.transform.parent;
            string own = BareName(go.transform);
            string container = parent != null ? BareName(parent) : "";
            // The right panel is UILibrarianInfoInCardPhase on the Combat Pages and Key Page tabs, and
            // UILibrarianEquipBookInfoPanel elsewhere; both open the same things.
            UI.UILibrarianInfoInCardPhase cardPhase = go.GetComponentInParent<UI.UILibrarianInfoInCardPhase>();
            UI.UILibrarianEquipBookInfoPanel info = cardPhase == null ? go.GetComponentInParent<UI.UILibrarianEquipBookInfoPanel>() : null;
            if ((cardPhase != null || info != null) && own == "SelectableTarget")
            {
                if (container == "Clicked")
                {
                    // Clicking the key page summary opens the Key Page tab.
                    TextMeshProUGUI name = cardPhase != null ? CardPhaseBookName(cardPhase) : InfoPanelBookName(info);
                    string bookName = name != null ? StateReader.Clean(name.text) : "";
                    return "Key page" + (bookName.Length > 0 ? " | " + bookName : "");
                }
                if (container == "PassiveSlotList")
                {
                    // OnPointerClickPassiveSlot opens the Passive Attribution window.
                    return "Passive Attribution";
                }
            }
            if (container == "EquipCardSlotView" && own == "SelectableTarget")
            {
                // The deck preview under the key page summary; clicking it opens the Combat Pages tab.
                return "Combat Pages | deck";
            }
            if (container == "PassButtons")
            {
                if (own == "UpArrow")
                {
                    return "Previous page";
                }
                if (own == "DownArrow")
                {
                    return "Next page";
                }
            }
            if (container == "ScrollBar" || container.StartsWith("Scrollbar", StringComparison.Ordinal))
            {
                if (own == "UpArrow" || own == "RaycastImageUp")
                {
                    return "Scroll up";
                }
                if (own == "DownArrow" || own == "RaycastImageDown")
                {
                    return "Scroll down";
                }
                if (own == "Scrollbar")
                {
                    return "Scrollbar";
                }
            }
            return null;
        }

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UILibrarianInfoInCardPhase, TextMeshProUGUI> CardPhaseBookName =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UILibrarianInfoInCardPhase, TextMeshProUGUI>("txt_BookName");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UILibrarianEquipBookInfoPanel, TextMeshProUGUI> InfoPanelBookName =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UILibrarianEquipBookInfoPanel, TextMeshProUGUI>("bookName");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIGiftPreviewSlot, GiftModel> GiftInSlot =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIGiftPreviewSlot, GiftModel>("Gift");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIDeckSlot, GameObject> DeckDeleteButton =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIDeckSlot, GameObject>("deleteButton");

        /// <summary>
        /// The Options window's volume bars: their only text is the number, so they're named after the window's
        /// field each one is (UIOptionWindow.allSound, bgmSound, effectSound, voiceSound).
        /// </summary>
        private static string SoundBarLabel(GameObject go)
        {
            UI.UIOptionSoundBar bar = go.GetComponentInParent<UI.UIOptionSoundBar>();
            UI.UIOptionWindow window = bar != null ? bar.GetComponentInParent<UI.UIOptionWindow>() : null;
            if (window == null)
            {
                return null;
            }
            string name = bar == window.allSound ? "Master volume" : bar == window.bgmSound ? "BGM volume"
                : bar == window.effectSound ? "Sound effects volume" : bar == window.voiceSound ? "Voice volume" : "Volume";
            return name + " | " + bar.GetValue();
        }

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIInvenEquipPageSlot, UI.UICustomGraphicObject> CardEquipButton =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIInvenEquipPageSlot, UI.UICustomGraphicObject>("button_Equip");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIInvenEquipPageSlot, UI.UICustomGraphicObject> CardPassiveButton =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIInvenEquipPageSlot, UI.UICustomGraphicObject>("button_PassiveSuccession");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIInvenEquipPageSlot, UI.UICustomGraphicObject> CardReleaseButton =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIInvenEquipPageSlot, UI.UICustomGraphicObject>("button_ReleaseButton");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIInvenEquipPageSlot, TextMeshProUGUI> CardEquipText =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIInvenEquipPageSlot, TextMeshProUGUI>("txt_equipButton");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIInvenEquipPageSlot, TextMeshProUGUI> CardReleaseText =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIInvenEquipPageSlot, TextMeshProUGUI>("txt_releaseButton");

        private static bool IsUnder(GameObject go, Component c)
        {
            return c != null && (go == c.gameObject || go.transform.IsChildOf(c.transform));
        }

        /// <summary>
        /// The buttons that open around a key page card (UIInvenEquipPageSlot.SetOperatingPanel). Their text is
        /// drawn only while hovered, so the card's name would otherwise label all of them. Equip and Release take
        /// the game's own words, which change with the page's state.
        /// </summary>
        private static string KeyPageCardButtonLabel(GameObject go)
        {
            UI.UIInvenEquipPageSlot card = go.GetComponentInParent<UI.UIInvenEquipPageSlot>();
            if (card == null)
            {
                return null;
            }
            if (IsUnder(go, CardEquipButton(card)))
            {
                TextMeshProUGUI t = CardEquipText(card);
                return t != null && t.text.Length > 0 ? StateReader.Clean(t.text) : "Equip";
            }
            if (IsUnder(go, CardPassiveButton(card)))
            {
                return "Attribute passives";
            }
            if (IsUnder(go, CardReleaseButton(card)))
            {
                TextMeshProUGUI t = CardReleaseText(card);
                return t != null && t.text.Length > 0 ? StateReader.Clean(t.text) : "Release passives";
            }
            return null;
        }

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIInvenFeedBookSlot, UI.UICustomGraphicObject> FeedPlus =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIInvenFeedBookSlot, UI.UICustomGraphicObject>("plusButton");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIInvenFeedBookSlot, UI.UICustomGraphicObject> FeedMinus =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIInvenFeedBookSlot, UI.UICustomGraphicObject>("minusButton");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIAddedFeedBookList, Button> QueuePrev =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIAddedFeedBookList, Button>("btn_prevPage");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIAddedFeedBookList, Button> QueueNext =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIAddedFeedBookList, Button>("btn_nextPage");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIInvitationDropBookSlot, TextMeshProUGUI> PickerCount =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIInvitationDropBookSlot, TextMeshProUGUI>("txt_bookNum");

        private static string BookName(LorId id)
        {
            return StateReader.Clean(Singleton<DropBookXmlList>.Instance.GetData(id, false)?.Name ?? GameAccess.IdText(id));
        }

        /// <summary>
        /// Books on the book-burning and Invitation screens are cover art with only a count ("x3") as text, so the
        /// count alone labeled them. Name the book, and say what the burn list's +/- buttons and arrows do.
        /// </summary>
        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIGiftPreviewSlot, GiftModel> PreviewGift =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIGiftPreviewSlot, GiftModel>("Gift");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIGiftInventory, UI.UIGiftInvenSlot> PickerEquippedSlot =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIGiftInventory, UI.UIGiftInvenSlot>("EquipedGiftSlot");

        private static readonly HarmonyLib.AccessTools.FieldRef<UI.UIGiftInventory, GiftPosition> PickerPart =
            HarmonyLib.AccessTools.FieldRefAccess<UI.UIGiftInventory, GiftPosition>("_currentPart");

        /// <summary>
        /// The Librarian Info tab's battle symbols. A slot and its eye toggle had the same text ("Mouth | name"),
        /// and the picker's entries have no text of their own until hovered, so they're named here: the slot
        /// (opens the picker), its eye (UIGiftPreviewSlot.OnClickToggle, shows or hides the symbol on the
        /// librarian), the picker's top slot (what the slot holds), its Unequip button (UIGiftInventory.OnClickUnequip) and its
        /// entries (OnClickGiftSlot).
        /// </summary>
        private static string BattleSymbolLabel(GameObject go)
        {
            UI.UIGiftPreviewSlot preview = go.GetComponentInParent<UI.UIGiftPreviewSlot>();
            if (preview != null)
            {
                GiftModel gift = PreviewGift(preview);
                string slot = BattleSymbols.SlotName(preview.GiftPartType);
                string name = gift != null ? StateReader.Clean(gift.GetName()) : "empty";
                if (go.transform.parent != null && BareName(go.transform.parent) == "ToggleFrame")
                {
                    string action = gift == null ? "Show/hide symbol" : gift.isShowEquipGift ? "Hide symbol (shown)" : "Show symbol (hidden)";
                    return action + " | " + slot + " | " + name;
                }
                return "Battle symbol slot | " + slot + " | " + name;
            }
            UI.UIGiftInvenSlot entry = go.GetComponentInParent<UI.UIGiftInvenSlot>();
            if (entry != null)
            {
                UI.UIGiftInventory picker = go.GetComponentInParent<UI.UIGiftInventory>();
                if (picker != null && PickerEquippedSlot(picker) == entry)
                {
                    // The top slot only shows the slot's symbol (its giftData is left over from the last slot shown
                    // when this one is empty); the picker's own Unequip button takes it off.
                    GiftPosition part = PickerPart(picker);
                    UnitDataModel unit = UI.UIController.Instance != null ? UI.UIController.Instance.CurrentUnit : null;
                    GiftModel equipped = unit?.GetEquippedGiftList().Find(g => g.ClassInfo.Position == part);
                    return "Equipped symbol | " + BattleSymbols.SlotName(part) + " | " + (equipped != null ? StateReader.Clean(equipped.GetName()) : "empty");
                }
                string name = entry.giftData != null ? StateReader.Clean(entry.giftData.GetName()) : "empty";
                string slot = entry.giftData != null ? BattleSymbols.SlotName(entry.giftData.ClassInfo.Position) + " | " : "";
                return "Equip symbol | " + slot + name;
            }
            if (BareName(go.transform) == "Unequip" && go.transform.parent != null && go.transform.parent.GetComponent<UI.UIGiftInventory>() != null)
            {
                UI.UIGiftInventory picker = go.transform.parent.GetComponent<UI.UIGiftInventory>();
                return "Unequip symbol | " + BattleSymbols.SlotName(PickerPart(picker));
            }
            return null;
        }

        private static string BookSlotLabel(GameObject go)
        {
            UI.UIAddedFeedBookList queue = go.GetComponentInParent<UI.UIAddedFeedBookList>();
            if (queue != null)
            {
                if (IsUnder(go, QueuePrev(queue)))
                {
                    return "Burn list | previous page";
                }
                if (IsUnder(go, QueueNext(queue)))
                {
                    return "Burn list | next page";
                }
            }
            UI.UIInvitationBookSlot invitation = go.GetComponentInParent<UI.UIInvitationBookSlot>();
            if (invitation != null)
            {
                if (invitation.Appliedbookid != null && invitation.Appliedbookid != LorId.None)
                {
                    return "Invitation slot | " + BookName(invitation.Appliedbookid);
                }
                return "Invitation slot | empty";
            }
            UI.UIBookSlot slot = go.GetComponentInParent<UI.UIBookSlot>();
            if (slot == null)
            {
                return null;
            }
            // An emptied slot shows "None" (UIBookSlot.SetEmptyViewSlot) but keeps the id of the book it held.
            TextMeshProUGUI shownName = Traverse.Create(slot).Field("BookName").GetValue<TextMeshProUGUI>();
            bool emptyView = shownName != null && shownName.text == TextDataModel.GetText("ui_book_bookname_emptybook", Array.Empty<object>());
            if (slot.BookId == null || slot.BookId == LorId.None || emptyView)
            {
                return "Empty book slot";
            }
            string name = BookName(slot.BookId);
            if (slot is UI.UIInvenFeedBookSlot owned)
            {
                if (IsUnder(go, FeedPlus(owned)))
                {
                    // The first-burn tutorial disables every slot once one book is listed (UIBookPanel.AddFeedingBook_Floor).
                    return "Add to burn list | " + name + (SlotDisabled(owned) ? " | disabled" : "");
                }
                if (IsUnder(go, FeedMinus(owned)))
                {
                    return "Remove from burn list | " + name;
                }
                return name + " | x" + owned.remainBookNum;
            }
            if (slot is UI.UIAddedFeedBookSlot queued)
            {
                return "Burn list | " + name + " | x" + queued.addedBookNum;
            }
            if (slot is UI.UIInvitationDropBookSlot picker)
            {
                TextMeshProUGUI count = PickerCount(picker);
                return count != null && count.text.Length > 0 ? name + " | " + StateReader.Clean(count.text) : name;
            }
            return name;
        }

        /// <summary>
        /// The conversation log's speaker icon replays a line's voice (CharacterDialogLog.OnclickVoiceButton); it has
        /// no text, so name it after its line. Lines without a voice show a crossed-out icon that does nothing.
        /// </summary>
        private static string StoryVoiceLabel(GameObject go)
        {
            CharacterDialogLog line = go.GetComponentInParent<CharacterDialogLog>();
            if (line == null || line.dialog == null || go.GetComponent<Button>() == null)
            {
                return null;
            }
            string voice = line.dialog.Voice;
            string what = string.IsNullOrEmpty(voice) || voice == "None" ? "No voice" : "Replay voice";
            string text = StateReader.Clean(line.dialog.Content);
            return what + " | " + (line.dialog.Teller == "Monologue" ? "" : StateReader.Clean(line.dialog.Teller) + ": ")
                + (text.Length > 40 ? text.Substring(0, 40) + "…" : text);
        }

        /// <summary>The Options window's dropdowns show only their value; name them after the setting.</summary>
        private static string DropdownLabel(GameObject go)
        {
            UI.UIOptionWindow window = go.GetComponentInParent<UI.UIOptionWindow>();
            if (window == null)
            {
                return null;
            }
            string setting = IsUnder(go, window.languageDropdown) ? "Language" : IsUnder(go, window.resolutionDropdown) ? "Resolution"
                : IsUnder(go, window.displayDropdown) ? "Display" : IsUnder(go, window.texQualityDropdown) ? "Texture quality" : null;
            if (setting == null)
            {
                return null;
            }
            string value = TextUnder(go, int.MaxValue);
            return value.Length > 0 ? setting + " | " + value : setting;
        }

        private static string DeckSlotName(UI.UIDeckSlot deck)
        {
            UI.DeckSlotModel model = deck.GetDeckSlot();
            return model.Deck == null || model.Deck.IsDeckEmpty() ? "Empty slot " + deck.DeckID : StateReader.Clean(model.Name);
        }

        /// <summary>
        /// The X that deletes a saved deck list has no text of its own; the parent fallback would name it after the
        /// deck, which reads like the row itself.
        /// </summary>
        private static string DeleteButtonLabel(GameObject go)
        {
            UI.UIDeckSlot deck = go.GetComponentInParent<UI.UIDeckSlot>();
            if (deck == null || deck.GetDeckSlot() == null)
            {
                return null;
            }
            GameObject x = DeckDeleteButton(deck);
            return x != null && (go == x || go.transform.IsChildOf(x.transform)) ? "Delete | " + DeckSlotName(deck) : null;
        }

        private static string FloorLabel(SephirahType sephirah)
        {
            return LibraryModel.Instance != null && LibraryModel.Instance.IsOpenedSephirah(sephirah) ? sephirah.ToString() : "";
        }

        private static bool OnlyHandlerUnder(GameObject parent, GameObject go)
        {
            foreach (MonoBehaviour mb in parent.GetComponentsInChildren<MonoBehaviour>(false))
            {
                if (mb != null && mb.isActiveAndEnabled && IsClickHandler(mb) && !mb.transform.IsChildOf(go.transform))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>The visible text inside go, or "" if it has none or more than maxTexts text objects.</summary>
        private static string TextUnder(GameObject go, int maxTexts)
        {
            TMP_Text[] tmps = go.GetComponentsInChildren<TMP_Text>(false);
            Text[] texts = go.GetComponentsInChildren<Text>(false);
            if (tmps.Length + texts.Length > maxTexts)
            {
                return "";
            }
            var sb = new StringBuilder();
            foreach (TMP_Text t in tmps)
            {
                Append(sb, Shown(t) ? t.text : null);
            }
            foreach (Text t in texts)
            {
                Append(sb, Shown(t) ? t.text : null);
            }
            return StateReader.Clean(sb.ToString());
        }

        // Panels keep the text of closed sub-panels (a book picker, another tab) under faded-out CanvasGroups;
        // that text isn't on screen and mustn't end up in a label.
        private static bool Shown(Graphic g)
        {
            return g.enabled && g.color.a > 0.05f && IsVisible(g);
        }

        private static void Append(StringBuilder sb, string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            string t = text.Trim();
            if (t.Length == 0)
            {
                return;
            }
            if (sb.Length > 0)
            {
                sb.Append(" | ");
            }
            sb.Append(t.Replace('\n', ' '));
        }

        public static string PathOf(GameObject go)
        {
            Transform p = go.transform.parent;
            return p != null ? p.name + "/" + go.name : go.name;
        }

        /// <summary>
        /// Visible text on screen (not only clickable), top-to-bottom. Occlusion isn't checked, so text behind a
        /// popup can be listed. The clickable list is the authority on what can be pressed.
        /// </summary>
        public static List<object> VisibleTexts()
        {
            var entries = new List<(float y, float x, string text)>();
            var seen = new HashSet<string>();
            var screenRect = new Rect(0, 0, Screen.width, Screen.height);
            // A popup or game window covers the screen; text under it is drawn but hidden or dimmed, and listing
            // it would make it look reachable.
            Transform modal = Flow.PopupRoot() ?? Flow.OverlayRoot(out _);
            void Consider(Graphic g, string text)
            {
                if (g == null || !g.isActiveAndEnabled || string.IsNullOrEmpty(text) || g.color.a <= 0.05f)
                {
                    return;
                }
                if (modal != null && !g.transform.IsChildOf(modal))
                {
                    return;
                }
                string clean = StateReader.Clean(text).Replace('\n', ' ');
                if (clean.Length == 0 || !IsVisible(g) || !TryScreenRect(g.rectTransform, out Rect r))
                {
                    return;
                }
                Rect v = Intersect(r, screenRect);
                if (v.width < 1 || v.height < 1)
                {
                    return;
                }
                Rect tl = ToTopLeft(v);
                string key = clean + "@" + (int)(tl.x / 8) + "," + (int)(tl.y / 8);
                if (seen.Add(key))
                {
                    entries.Add((tl.y, tl.x, clean));
                }
            }
            foreach (TMP_Text t in SceneObjects.All<TMP_Text>())
            {
                Consider(t, t.text);
            }
            foreach (Text t in SceneObjects.All<Text>())
            {
                Consider(t, t.text);
            }
            entries.Sort((a, b) =>
            {
                int byRow = Mathf.RoundToInt(a.y / 20f).CompareTo(Mathf.RoundToInt(b.y / 20f));
                return byRow != 0 ? byRow : a.x.CompareTo(b.x);
            });
            var list = new List<object>();
            foreach ((float y, float x, string text) in entries)
            {
                if (list.Count >= MaxTexts)
                {
                    list.Add("... (more text omitted)");
                    break;
                }
                list.Add(new JsonObject { { "text", text }, { "x", (int)x }, { "y", (int)y } });
            }
            return list;
        }

        // Faded-out CanvasGroups and disabled canvases are the game's usual way to hide panels.
        private static bool IsVisible(Graphic g)
        {
            if (g.canvas == null || !g.canvas.isActiveAndEnabled)
            {
                return false;
            }
            return GroupsVisible(g.transform);
        }

        /// <summary>
        /// No enclosing CanvasGroup is faded out. A faded panel can still take raycasts (the key page buttons stay
        /// hit-testable after leaving that tab), but a player can't see or aim at it.
        /// </summary>
        private static bool GroupsVisible(Transform start)
        {
            Transform t = start;
            while (t != null)
            {
                CanvasGroup cg = t.GetComponent<CanvasGroup>();
                if (cg != null && cg.enabled)
                {
                    if (cg.alpha <= 0.05f)
                    {
                        return false;
                    }
                    if (cg.ignoreParentGroups)
                    {
                        break;
                    }
                }
                t = t.parent;
            }
            return true;
        }
    }
}

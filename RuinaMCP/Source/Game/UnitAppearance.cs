using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RuinaMCP.Mcp;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// get_keypage_appearance: one battle unit drawn on its own. A unit is a CharacterAppearance (2D sprite renderers
    /// for its parts, plus effect sprites and particles) under its BattleUnitView; a mid-battle change of form
    /// (BattleUnitView.ChangeEgoSkin, e.g. Angela's phases in Malkuth's Realization) replaces that object, so
    /// view.charAppearance is always the current form. Its renderers are moved for one render to a layer no camera
    /// draws, a temporary orthographic camera looking the way the battle's character camera does renders only that
    /// layer onto a transparent background, and the layers are put back, all within one call on the main thread.
    /// The battle's own screen filters (post-processing on its cameras) aren't applied.
    /// </summary>
    internal static class UnitAppearance
    {
        /// <summary>Pixel height of the image; the width follows the unit's shape.</summary>
        private const int ImageHeight = 768;

        private const int MaxImageWidth = 2048;

        /// <summary>Margin around the sprites' bounds, as a fraction of their size.</summary>
        private const float Margin = 0.06f;

        private static readonly AccessTools.FieldRef<BattleCamManager, Camera> CharacterCam =
            AccessTools.FieldRefAccess<BattleCamManager, Camera>("_characterCam");

        /// <summary>
        /// The game's own name for the form a unit is drawn in ('appearance' in the state), or null while it isn't
        /// drawn. It comes from the object get_keypage_appearance draws, so the two always agree. BattleUnitView's
        /// skin info isn't used: it has no name for the default form, and keeps the asked-for one when loading it fails.
        /// </summary>
        public static string FormName(BattleUnitModel unit)
        {
            CharacterAppearance appearance = Drawn(unit);
            if (appearance == null)
            {
                return null;
            }
            // resourceName is empty for a prefab loaded from Resources instead of an asset bundle.
            string name = string.IsNullOrEmpty(appearance.resourceName) ? appearance.gameObject.name : appearance.resourceName;
            name = name.Replace("[Prefab]", "").Replace("(Clone)", "").Trim();
            const string prefix = "Appearance_";
            return name.StartsWith(prefix, System.StringComparison.Ordinal) ? name.Substring(prefix.Length) : name;
        }

        private static CharacterAppearance Drawn(BattleUnitModel unit)
        {
            CharacterAppearance appearance = unit.view != null ? unit.view.charAppearance : null;
            return appearance != null && appearance.gameObject.activeInHierarchy ? appearance : null;
        }

        public static (string name, string form, byte[] png) Capture(int unitId)
        {
            if (!GameAccess.InBattleScene())
            {
                throw new ToolException("get_keypage_appearance works in battle only: it draws a battle unit as it looks now.");
            }
            // Only while the scene's pages are being chosen: the units stand still, so the capture shows the form rather
            // than a frame of an attack, and nothing about the clash is revealed early.
            if (StateReader.CurrentAwaiting(out _) != "assign_cards")
            {
                throw new ToolException("get_keypage_appearance works only while choosing pages for the scene (awaiting is 'assign_cards').");
            }
            BattleUnitModel unit = BattleObjectManager.instance.GetList().FirstOrDefault(u => u.id == unitId)
                ?? throw new ToolException("No unit " + unitId + " in this battle. See battle.librarians and battle.enemies.");
            if (unit.IsDead())
            {
                throw new ToolException("Unit " + unitId + " is dead and no longer drawn.");
            }
            CharacterAppearance appearance = Drawn(unit);
            if (appearance == null)
            {
                throw new ToolException("Unit " + unitId + " isn't drawn right now.");
            }

            BattleCamManager cams = SingletonBehavior<BattleCamManager>.Instance;
            Camera reference = cams != null ? (CharacterCam(cams) ?? cams.mainCam) : Camera.main;
            Quaternion rotation = reference != null ? reference.transform.rotation : Quaternion.identity;
            return (StateReader.UnitName(unit), FormName(unit), Render(appearance, rotation, "Unit " + unitId));
        }

        /// <summary>
        /// get_librarian_appearance: a librarian as the library screens draw them. Those screens don't draw the
        /// figure in the scene: UICharacterRenderer keeps a CharacterAppearance per listed librarian (slots 0-9 for
        /// the librarian lists, slot 10 for the Librarian Info and Customize Librarian preview) and renders each with
        /// its own camera into the texture the screen shows. This draws that same CharacterAppearance alone, the way
        /// get_keypage_appearance draws a battle unit. Only librarians the screen's list shows, as get_librarian.
        /// </summary>
        public static (string name, byte[] png) CaptureLibrarian(string floor, int slot)
        {
            UnitDataModel unit = Library.ListedLibrarian(floor, slot);
            UI.UICharacterRenderer renderer = SingletonBehavior<UI.UICharacterRenderer>.Instance;
            int index = -1;
            if (renderer != null && renderer.characterList != null)
            {
                // Prefer a list slot: slot 10 is the Customize Librarian preview, which can hold unsaved changes.
                for (int i = 0; i < renderer.characterList.Count; i++)
                {
                    UI.UICharacter c = renderer.characterList[i];
                    if (c != null && c.unitModel == unit && c.unitAppearance != null && (index < 0 || index == 10))
                    {
                        index = i;
                    }
                }
            }
            if (index < 0)
            {
                throw new ToolException(unit.name + " isn't drawn on this screen yet.");
            }
            CharacterAppearance appearance = renderer.characterList[index].unitAppearance;
            if (!appearance.gameObject.activeInHierarchy)
            {
                throw new ToolException(unit.name + " isn't drawn on this screen right now.");
            }
            Camera reference = renderer.cameraList != null && index < renderer.cameraList.Count ? renderer.cameraList[index] : null;
            Quaternion rotation = reference != null ? reference.transform.rotation : Quaternion.identity;
            return (unit.name, Render(appearance, rotation, unit.name));
        }

        /// <summary>
        /// Draws one CharacterAppearance alone: its renderers move for one render to a layer no camera draws, a
        /// temporary orthographic camera looking along rotation renders that layer onto a transparent background,
        /// and the layers are put back. Main thread only.
        /// </summary>
        private static byte[] Render(CharacterAppearance appearance, Quaternion rotation, string who)
        {
            var renderers = new List<Renderer>();
            foreach (Renderer r in appearance.GetComponentsInChildren<Renderer>(false))
            {
                if (r.enabled)
                {
                    renderers.Add(r);
                }
            }
            if (renderers.Count == 0)
            {
                throw new ToolException(who + " has nothing drawn right now.");
            }

            // Frame the sprites (particles can spread far, so they're drawn but don't size the frame).
            Bounds? frame = null;
            foreach (Renderer r in renderers)
            {
                if (r is SpriteRenderer sprite && sprite.sprite != null)
                {
                    frame = frame.HasValue ? Encapsulate(frame.Value, r.bounds) : r.bounds;
                }
            }
            if (!frame.HasValue)
            {
                foreach (Renderer r in renderers)
                {
                    frame = frame.HasValue ? Encapsulate(frame.Value, r.bounds) : r.bounds;
                }
            }
            (Vector3 center, float width, float height) = FrameInView(frame.Value, rotation);
            width *= 1f + Margin * 2f;
            height *= 1f + Margin * 2f;
            if (width <= 0f || height <= 0f)
            {
                throw new ToolException(who + " has no visible size right now.");
            }

            int layer = FreeLayer();
            int pixelsHigh = ImageHeight;
            int pixelsWide = Mathf.Clamp(Mathf.CeilToInt(ImageHeight * width / height), 16, MaxImageWidth);

            var layers = new Dictionary<GameObject, int>();
            var camObject = new GameObject("RuinaMCP appearance camera");
            RenderTexture rt = RenderTexture.GetTemporary(pixelsWide, pixelsHigh, 24, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(pixelsWide, pixelsHigh, TextureFormat.RGBA32, false);
            try
            {
                foreach (Renderer r in renderers)
                {
                    if (!layers.ContainsKey(r.gameObject))
                    {
                        layers[r.gameObject] = r.gameObject.layer;
                        r.gameObject.layer = layer;
                    }
                }
                Camera cam = camObject.AddComponent<Camera>();
                cam.enabled = false;
                cam.orthographic = true;
                cam.orthographicSize = height / 2f;
                cam.aspect = width / height;
                cam.transform.rotation = rotation;
                cam.transform.position = center - rotation * Vector3.forward * 100f;
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = 1000f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                cam.cullingMask = 1 << layer;
                cam.allowHDR = false;
                cam.allowMSAA = false;
                cam.targetTexture = rt;
                cam.Render();
                cam.targetTexture = null;

                RenderTexture.active = rt;
                image.ReadPixels(new Rect(0, 0, pixelsWide, pixelsHigh), 0, 0);
                image.Apply();
                return image.EncodeToPNG();
            }
            finally
            {
                foreach (KeyValuePair<GameObject, int> kv in layers)
                {
                    if (kv.Key != null)
                    {
                        kv.Key.layer = kv.Value;
                    }
                }
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                Object.Destroy(image);
                Object.Destroy(camObject);
            }
        }

        private static Bounds Encapsulate(Bounds a, Bounds b)
        {
            a.Encapsulate(b);
            return a;
        }

        /// <summary>The bounds' center, and their width and height as the camera (looking along rotation) sees them.</summary>
        private static (Vector3, float, float) FrameInView(Bounds b, Quaternion rotation)
        {
            Quaternion toView = Quaternion.Inverse(rotation);
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3(
                    (i & 1) == 0 ? b.min.x : b.max.x,
                    (i & 2) == 0 ? b.min.y : b.max.y,
                    (i & 4) == 0 ? b.min.z : b.max.z);
                Vector3 v = toView * corner;
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
            Vector3 centerInView = (min + max) / 2f;
            return (rotation * centerInView, max.x - min.x, max.y - min.y);
        }

        /// <summary>A layer with no name: nothing in the game draws or collides on it.</summary>
        private static int FreeLayer()
        {
            for (int i = 31; i >= 8; i--)
            {
                if (string.IsNullOrEmpty(LayerMask.LayerToName(i)))
                {
                    return i;
                }
            }
            throw new ToolException("No free render layer to draw the character on.");
        }
    }
}

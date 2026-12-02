using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace WayBackHomeTargetVisible
{
    // The Home abnormality page's target buf (EmotionCardAbility_waybackhome2.BattleUnitBuf_Emotion_WayBackHome_Target)
    // has keywordIconId "WayBackHome_Target", but the game ships no sprite with that name, so GetBufIcon() returns
    // null and the buf is invisible in battle. This postfix supplies the mod's own icon for that buf only.
    [HarmonyPatch(typeof(BattleUnitBuf), nameof(BattleUnitBuf.GetBufIcon))]
    internal static class TargetBufIcon
    {
        private const string IconFileName = "WayBackHome_Target.png";

        private static Sprite _icon;
        private static bool _loadAttempted;

        private static void Postfix(BattleUnitBuf __instance, ref Sprite __result)
        {
            if (__result != null)
            {
                return;
            }
            if (!(__instance is EmotionCardAbility_waybackhome2.BattleUnitBuf_Emotion_WayBackHome_Target))
            {
                return;
            }

            // Load once; if the file is missing, log once instead of on every frame the buf is drawn.
            if (!_loadAttempted)
            {
                _loadAttempted = true;
                _icon = LoadIcon();
            }

            __result = _icon;
        }

        private static Sprite LoadIcon()
        {
            // Assemblies\<dll> -> <mod folder>\Resource\<icon>
            string dllDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string path = Path.GetFullPath(Path.Combine(dllDir, "..", "Resource", IconFileName));

            if (!File.Exists(path))
            {
                Debug.LogError(Initializer.LogPrefix + "Icon not found at: " + path);
                return null;
            }

            Texture2D texture = new Texture2D(2, 2);
            if (!texture.LoadImage(File.ReadAllBytes(path)))
            {
                Debug.LogError(Initializer.LogPrefix + "Could not decode icon at: " + path);
                return null;
            }
            return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}

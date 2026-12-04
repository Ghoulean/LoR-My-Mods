using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using LOR_XML;
using UnityEngine;

namespace WayBackHomeTargetVisible
{
    public class BattleUnitBuf_WayBackHomeTracker : BattleUnitBuf
    {
        public const string KeywordId = "WayBackHomeTargetVisible_Tracker";

        private const string IconFileName = "WayBackHome_Target.png";
        private const string TrackerName = "Road Home Counter";

        private static readonly AccessTools.FieldRef<BattleUnitBuf, Sprite> BufIconRef =
            AccessTools.FieldRefAccess<BattleUnitBuf, Sprite>("_bufIcon");
        private static readonly AccessTools.FieldRef<BattleUnitBuf, bool> IconInitRef =
            AccessTools.FieldRefAccess<BattleUnitBuf, bool>("_iconInit");
        private static readonly AccessTools.FieldRef<BattleEffectTextsXmlList, Dictionary<string, BattleEffectText>> EffectTextsRef =
            AccessTools.FieldRefAccess<BattleEffectTextsXmlList, Dictionary<string, BattleEffectText>>("_dictionary");

        private static Sprite _icon;
        private static bool _iconLoadAttempted;

        protected override string keywordId
        {
            get
            {
                return KeywordId;
            }
        }

        public override void Init(BattleUnitModel owner)
        {
            base.Init(owner);

            BufIconRef(this) = GetIcon();
            IconInitRef(this) = true;

            EnsureEffectText();
        }

        private static void EnsureEffectText()
        {
            Dictionary<string, BattleEffectText> texts = EffectTextsRef(Singleton<BattleEffectTextsXmlList>.Instance);
            if (texts != null && !texts.ContainsKey(KeywordId))
            {
                texts.Add(KeywordId, new BattleEffectText { ID = KeywordId, Name = TrackerName, Desc = string.Empty });
            }
        }

        private static Sprite GetIcon()
        {
            if (!_iconLoadAttempted)
            {
                _iconLoadAttempted = true;
                _icon = LoadIcon();
            }
            return _icon;
        }

        private static Sprite LoadIcon()
        {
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

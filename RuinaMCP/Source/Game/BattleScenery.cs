using System;
using System.Reflection;
using HarmonyLib;
using RuinaMCP.Mcp;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The battle's map and music, for the state. Read only when a state is asked for.
    ///
    /// The music is read from what's playing, not worked out from the map: several maps list a track that never
    /// plays (The Black Silence's list the Circus's), and scripted fights set theirs apart from the map.
    /// </summary>
    internal static class BattleScenery
    {
        private const int BlackSilenceStage = 60003;

        private static readonly FieldInfo FadeRatio = AccessTools.Field(typeof(BattleSoundManager), "volumeBgmRatio");
        private static readonly FieldInfo EnemySource = AccessTools.Field(typeof(BattleSoundManager), "_currentEnemyTheme");

        /// <summary>The map on screen, or null when there is none.</summary>
        public static JsonObject Map()
        {
            MapManager map = CurrentMap();
            return map != null ? MapJson(map) : null;
        }

        /// <summary>The track playing, or null for silence.</summary>
        public static JsonObject Music()
        {
            MapManager map = CurrentMap();
            AudioClip clip = map != null ? CurrentClip(map) : null;
            return clip != null ? MusicJson(clip) : null;
        }

        private static MapManager CurrentMap()
        {
            if (!GameAccess.InBattleScene())
            {
                return null;
            }
            BattleSceneRoot root = SceneObjects.Singleton<BattleSceneRoot>();
            return root != null ? root.currentMapObject : null;
        }

        /// <summary>The track heard; null when the theme has been faded out (BattleSoundManager.EndBgm) with nothing in its place.</summary>
        private static AudioClip CurrentClip(MapManager map)
        {
            BattleSoundManager sound = SceneObjects.Singleton<BattleSoundManager>();
            if (sound == null)
            {
                return null;
            }
            bool faded = FadeRatio != null && (float)FadeRatio.GetValue(sound) <= 0f;
            if (!faded)
            {
                return sound.CurrentPlayingTheme != null ? sound.CurrentPlayingTheme.clip : null;
            }
            // Blue Star fades the theme out and plays its own song as a looping sound effect on the map.
            foreach (AudioSource source in map.GetComponentsInChildren<AudioSource>())
            {
                if (source.isPlaying && source.loop && source.clip != null
                    && source.clip.name.IndexOf("bgm", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return source.clip;
                }
            }
            return null;
        }

        private static JsonObject MapJson(MapManager map)
        {
            string id = map.name.Replace("(Clone)", "").Trim();
            string kind = map.isEgo ? "ego"
                : id.EndsWith("_Map", StringComparison.Ordinal) ? "floor"
                : GameAccess.Stage.stageType == StageType.Creature ? "abnormality" : "reception";
            return new JsonObject { { "name", BattleSceneryNames.Map(id) }, { "id", id }, { "kind", kind } };
        }

        private static JsonObject MusicJson(AudioClip clip)
        {
            return new JsonObject { { "name", BattleSceneryNames.Track(clip.name) }, { "id", clip.name }, { "side", Side() } };
        }

        /// <summary>
        /// Whose theme it is. In most receptions the side with more emotion coins has its theme played
        /// (BattleSoundManager.CheckTheme); in the others the fight sets the music and that rule is off.
        /// </summary>
        private static string Side()
        {
            BattleSoundManager sound = SceneObjects.Singleton<BattleSoundManager>();
            if (GameAccess.Stage.stageType == StageType.Creature || sound.IsFinalFinalBattle()
                || GameAccess.Stage.GetStageModel().ClassInfo.id == BlackSilenceStage)
            {
                return "scripted";
            }
            return sound.CurrentPlayingTheme == EnemySource?.GetValue(sound) as AudioSource ? "enemies" : "librarians";
        }
    }
}

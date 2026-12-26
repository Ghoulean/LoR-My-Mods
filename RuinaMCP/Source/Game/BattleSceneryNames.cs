using System;
using System.Collections.Generic;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Readable names for the game's battle maps and tracks. The game shows neither to the player, so it has no
    /// localized names for them: maps go by their prefab, tracks by their audio file, many of them Korean or left
    /// over from another use ("09_Emergency1" plays in Keter's Realization). Anything not listed (a mod's) keeps its own name.
    /// </summary>
    internal static class BattleSceneryNames
    {
        /// <summary>From a map object's name: "MALKUTH_Map(Clone)", "InvitationMap_Xiao", "CreatureMap_BigBird".</summary>
        public static string Map(string id)
        {
            string key = id;
            foreach (string prefix in new[] { "InvitationMap_", "CreatureMap_" })
            {
                if (key.StartsWith(prefix, StringComparison.Ordinal))
                {
                    key = key.Substring(prefix.Length);
                }
            }
            return Maps.TryGetValue(key, out string name) ? name : key;
        }

        public static string Track(string clip)
        {
            return Tracks.TryGetValue(clip, out string name) ? name : clip;
        }

        // The game spells some names two ways (SilentGirl_FINAL in the stage list, SilentGirl_Final in the prefab).
        private static readonly Dictionary<string, string> Maps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "HOKMA_Map", "Floor of Religion" },
            { "Philip2", "Wedge Office, map 2" },
            { "Philip3", "Wedge Office, map 3" },
            { "HOD_Map", "Floor of Literature" },
            { "SingingMachine", "Singing Machine" },
            { "RedHood", "Little Red Riding Hooded Mercenary" },
            { "Nothing", "Nothing There" },
            { "Porccubus", "Porccubus" },
            { "Lumberjack", "Warm-hearted Woodsman" },
            { "SpiderBud", "Spider Bud" },
            { "Tomerry", "Tomerry" },
            { "Latitia", "Laetitia" },
            { "KnightOfDespair", "The Knight of Despair" },
            { "BINAH_Map", "Floor of Philosophy" },
            { "Pinocchio", "Pinocchio" },
            { "HokmaFirst", "The Burrowing Heaven" },
            { "Murderer", "Forsaken Murderer" },
            { "CHESED_Map", "Floor of Social Sciences" },
            { "Mountain", "Mountain of Smiling Bodies" },
            { "YESOD_Map", "Floor of Technological Sciences" },
            { "BloodBath", "Bloodbath" },
            { "AnythingCanHelp", "All-Around Helper" },
            { "WayBackHome", "The Road Home & Scaredy Cat" },
            { "Teddy", "Happy Teddy Bear" },
            { "BigBadWolf", "Big and Will be Bad Wolf" },
            { "GalaxyChild", "Child of the Galaxy" },
            { "BlackSilence4", "The Black Silence, phase 4" },
            { "ServantOfWrath", "The Servant of Wrath" },
            { "BlackSilence3", "The Black Silence, phase 3" },
            { "Philip1", "Wedge Office, map 1" },
            { "GalaxyChild_FINAL", "Child of the Galaxy" },
            { "Orchestra", "The Silent Orchestra" },
            { "QueenOfHatred", "The Queen of Hatred" },
            { "BlackSilence2", "The Black Silence, phase 2" },
            { "ShyLookToday_FINAL", "Today’s Shy Look" },
            { "Butterfly", "The Funeral of the Dead Butterflies" },
            { "Queenbee", "Queen Bee" },
            { "Circus", "The 8 o’Clock Circus" },
            { "BlackSwan", "Dream of a Black Swan" },
            { "Alriune", "Alriune" },
            { "SmallBird_Final", "Punishing Bird" },
            { "Scarecrow", "Scarecrow Searching for Wisdom" },
            { "ScorchedGirl", "Scorched Girl" },
            { "Yan", "Yan" },
            { "BigBird", "Big Bird" },
            { "FairyFestival", "Fairy Festival" },
            { "Nosferatu", "Nosferatu" },
            { "ApocalypseBird", "Apocalypse Bird" },
            { "TIPHERETH_Map", "Floor of Natural Sciences" },
            { "GEBURAH_Map", "Floor of Language" },
            { "ShyLookToday", "Today’s Shy Look" },
            { "Ozma", "Ozma" },
            { "UniverseFragment", "Fragment of the Universe" },
            { "SnowWhite", "Snow White’s Apple" },
            { "NETZACH_Map", "Floor of Art" },
            { "WhiteNight", "WhiteNight" },
            { "SnowQueen", "The Snow Queen" },
            { "CryingChild", "The Crying Children" },
            { "KETHER_Map", "Floor of General Works" },
            { "ThePriceOfSilence", "The Price of Silence" },
            { "ClownOfNihil", "The Jester of Nihil" },
            { "HeartOfAspiration", "Heart of Aspiration" },
            { "Wizard", "The Adult who Tells Lies" },
            { "Xiao", "Xiao" },
            { "QueenOfHatred_FINAL", "The Queen of Hatred" },
            { "LongBird", "Judgement Bird" },
            { "Porccubus_FINAL", "Porccubus" },
            { "RedShoes", "The Red Shoes" },
            { "KingOfGreed", "The King of Greed" },
            { "SmallBird", "Punishing Bird" },
            { "MALKUTH_Map", "Floor of History" },
            { "Freischutz", "Der Freischütz" },
            { "BlueStar", "Blue Star" },
            { "ReverberationBand1", "The Reverb Ensemble Distorted, map 1" },
            { "HeartOfAspiration_FINAL", "Heart of Aspiration" },
            { "SilentGirl_Final", "Silent Girl" },
            { "Pinocchio_FINAL", "Pinocchio" },
            { "BloodBath_FINAL", "Bloodbath" },
            { "ReverberationBand4", "The Reverb Ensemble Distorted, map 4" },
            { "ReverberationBand3", "The Reverb Ensemble Distorted, map 3" },
            { "ReverberationBand2", "The Reverb Ensemble Distorted, map 2" },
            { "SnowQueen_Final", "The Snow Queen" },
        };

        private static readonly Dictionary<string, string> Tracks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "호크마_구간1", "Floor of Religion, theme 1" },
            { "호크마_구간2", "Floor of Religion, theme 2" },
            { "호크마_구간3", "Floor of Religion, theme 3" },
            { "호드_구간1", "Floor of Literature, theme 1" },
            { "호드_구간2", "Floor of Literature, theme 2" },
            { "호드_구간3", "Floor of Literature, theme 3" },
            { "비나_구간1", "Floor of Philosophy, theme 1" },
            { "비나_구간2", "Floor of Philosophy, theme 2" },
            { "비나_구간3", "Floor of Philosophy, theme 3" },
            { "헤세드_구간1", "Floor of Social Sciences, theme 1" },
            { "헤세드_구간2", "Floor of Social Sciences, theme 2" },
            { "헤세드_구간3", "Floor of Social Sciences, theme 3" },
            { "예소드_구간1", "Floor of Technological Sciences, theme 1" },
            { "예소드_구간2", "Floor of Technological Sciences, theme 2" },
            { "예소드_구간3", "Floor of Technological Sciences, theme 3" },
            { "티페리트_구간1", "Floor of Natural Sciences, theme 1" },
            { "티페리트_구간2", "Floor of Natural Sciences, theme 2" },
            { "티페리트_구간3", "Floor of Natural Sciences, theme 3" },
            { "게부라_구간1", "Floor of Language, theme 1" },
            { "게부라 구간2", "Floor of Language, theme 2" },
            { "게부라_구간3", "Floor of Language, theme 3" },
            { "네짜흐_구간1", "Floor of Art, theme 1" },
            { "네짜흐_구간2", "Floor of Art, theme 2" },
            { "네짜흐_구간3", "Floor of Art, theme 3" },
            { "케테르_구간1", "Floor of General Works, theme 1" },
            { "케테르_구간2", "Floor of General Works, theme 2" },
            { "케테르_구간3", "Floor of General Works, theme 3" },
            { "말쿠트_구간1", "Floor of History, theme 1" },
            { "말쿠트_구간2", "Floor of History, theme 2" },
            { "LOR_말쿠트_구간3_BGM_(B_LOOP)", "Floor of History, theme 3" },
            { "초반적전투_BGM_(구간1)", "Enemy theme 1" },
            { "초반적전투_BGM_(구간2)", "Enemy theme 2" },
            { "초반적전투_BGM_(구간3)", "Enemy theme 3" },
            { "롤랑 보스전_구간1", "Roland’s battle theme, part 1" },
            { "롤랑 보스전_구간2", "Roland’s battle theme, part 2" },
            { "롤랑 보스전_구간3", "Roland’s battle theme, part 3" },
            { "앤젤라 보스전_구간1", "Angela’s battle theme, part 1" },
            { "앤젤라 보스전_구간2", "Angela’s battle theme, part 2" },
            { "앤젤라 보스전_구간3", "Angela’s battle theme, part 3" },
            { "WhiteNight_Phase2_Bgm", "WhiteNight, phase 2" },
            { "WhiteNight_Phase3_Bgm", "WhiteNight, phase 3" },
            { "WhiteNight_Phase3_SpecialBgm", "WhiteNight, phase 3 (special)" },
            { "BlueStar_Bgm", "Blue Star’s song" },
            { "Gone Angels_Start", "Gone Angels" },
            { "Gone Angels_Loop", "Gone Angels" },
            { "머리눈발톱", "Head, Eye and Claw" },
            { "환상체전투_1단계_BGM", "Abnormality battle, tier 1" },
            { "환상체전투_2단계", "Abnormality battle, tier 2" },
            { "환상체전투_3단계", "Abnormality battle, tier 3" },
            { "서커스전투bgm", "The 8 o’Clock Circus" },
            { "Cry_Phase1Bgm", "The Crying Children, phase 1" },
            { "And Then is Heard No More_Loop", "And Then Is Heard No More" },
            { "Dark Fantasy Studio- Warriors", "Warriors (Dark Fantasy Studio)" },
            { "From a Place of Love_Loop", "From a Place of Love" },
            { "Iron Lotus_Master_YK_LOOP", "Iron Lotus" },
            { "Children of the City_Master_GM_LOOP", "Children of the City" },
            { "RedMistBgm", "The Red Mist" },
            { "Reverberation1st_Asiyah", "The Reverberation Ensemble, lower floors" },
            { "Reverberation1st_Briah", "The Reverberation Ensemble, middle floors" },
            { "Reverberation1st_Atziluth", "The Reverberation Ensemble, upper floors" },
            { "Reverberation1st_Argalia", "The Reverberation Ensemble, Argalia" },
            { "09_Emergency1", "Keter’s Realization, Bloodbath" },
            { "16_Story5", "Keter’s Realization, Heart of Aspiration" },
            { "14_Story3", "Keter’s Realization, Pinocchio" },
            { "SnowQueen_Default", "Keter’s Realization, The Snow Queen" },
            { "15_Story4", "Keter’s Realization, Silent Girl, part 1" },
            { "Emergency3", "Keter’s Realization, Silent Girl, part 2" },
            { "9-Dark_Fantasy_Studio-Sun_and_moon.ogg2", "Keter’s Realization, Silent Girl, part 3" },
            { "잔향악단_뒤틀림_하층", "The Reverb Ensemble Distorted, act 1" },
            { "잔향악단_뒤틀림_중층", "The Reverb Ensemble Distorted, act 2" },
            { "잔향악단_뒤틀림_상층", "The Reverb Ensemble Distorted, act 3" },
        };
    }
}

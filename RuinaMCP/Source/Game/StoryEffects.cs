using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LOR_XML;
using StoryScene;
using WorkParser;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Describes what a story line shows and plays besides its text, from the episode's effect file
    /// (StoryManager.effectDefinition: one DlgEffect per line that changes something, keyed by the Dialog's ID, as
    /// StoryManager.ChangeVisual applies them): sound effects, screen filters, backgrounds, characters entering,
    /// leaving or shaking, emotion marks and body sprite changes (transformations, wounds). Effects that only
    /// restate what is already on screen are left out, so most lines have none.
    /// </summary>
    internal static class StoryEffects
    {
        /// <summary>What the screen shows so far in a story segment, to report only changes.</summary>
        public sealed class Tracker
        {
            public string Bg;
            public string Filter;
            public readonly Dictionary<string, string> Bodies = new Dictionary<string, string>();
            public readonly HashSet<string> Present = new HashSet<string>();
        }

        // CamFilterController.SetFilter's filters, as a player sees them. Unknown ones are reported by name.
        private static readonly Dictionary<string, string> FilterText = new Dictionary<string, string>
        {
            { "Blood", "blood splashes across the screen, which shakes" },
            { "Blood_LEFT", "blood splashes across the screen from the left, which shakes" },
            { "Blood_RIGHT", "blood splashes across the screen from the right, which shakes" },
            { "Vibration", "the screen shakes" },
            { "Vibration_weak", "the screen trembles" },
            { "Vibration_blink", "the screen shakes and flickers" },
            { "EarthQuake_fire", "the screen quakes, wreathed in fire" },
            { "EarthQuake_fadeout", "the screen quakes and fades out" },
            { "OldTV", "an old TV look (a recording or memory)" },
            { "Old_Film", "an old film look (a memory)" },
            { "Emergency_TV", "an emergency broadcast look" },
            { "Noise", "static noise" },
            { "Paper", "a paper texture" },
            { "Fog", "fog" },
            { "Heat", "heat haze" },
            { "Fadein", "the scene fades in" },
            { "Fadeout", "the scene fades out" },
            { "Black_fadein", "the scene fades in from black" },
            { "Black_fadein_long", "the scene slowly fades in from black" },
            { "PillarOfLight", "a pillar of light" },
            { "BloomAndPillarOfLight", "a glow and a pillar of light" },
            { "LightPole", "a pole of light" },
            { "Bloom", "a glow" },
        };

        // Filters that stay until cleared, so their end is worth a note.
        private static readonly HashSet<string> LastingFilters = new HashSet<string> { "OldTV", "Old_Film", "Emergency_TV", "Noise", "Paper", "Fog", "Heat" };

        // Backgrounds that aren't a place or an illustration.
        private static readonly Dictionary<string, string> PlainBackgrounds = new Dictionary<string, string>
        {
            { "검은화면", "the screen goes black" },
            { "검은화면_반투명", "the screen darkens" },
            { "검은화면_투명", null },
            { "공백화면", "the screen goes blank" },
        };

        private static readonly HashSet<string> PlainBodies = new HashSet<string> { "nomal", "normal", "base", "None", "" };

        /// <summary>
        /// The effects of one line, as short sentences (empty when it changes nothing worth telling). capture is
        /// set when it brings a new background or a changed body: something a screenshot shows better than words.
        /// </summary>
        public static List<object> Describe(SceneEffect scene, Dialog d, Tracker t, out bool capture)
        {
            capture = false;
            var effects = new List<object>();
            DlgEffect e = scene?.dlgEffectList?.Find(x => x.ID == d.ID);
            if (e == null)
            {
                return effects;
            }
            HashSet<string> hidden = HiddenNames();

            string bg = e.bg?.src;
            if (!string.IsNullOrEmpty(bg) && bg != "None" && bg != t.Bg)
            {
                t.Bg = bg;
                if (PlainBackgrounds.TryGetValue(bg, out string plain))
                {
                    if (plain != null)
                    {
                        effects.Add(plain);
                    }
                }
                else
                {
                    effects.Add("background: " + (bg == "도서관 내부" ? "inside the Library" : bg));
                    capture = true;
                }
            }
            if (e.bgChangeState == StoryBgChangeAnim.Fade)
            {
                effects.Add("the scene fades");
            }
            else if (e.bgChangeState == StoryBgChangeAnim.Broken)
            {
                effects.Add("the scene shatters");
            }

            string filter = e.filter?.src;
            if (filter == "OffAll")
            {
                if (t.Filter != null && LastingFilters.Contains(t.Filter))
                {
                    effects.Add("the " + FilterText[t.Filter].Replace("an ", "").Replace("a ", "") + " ends");
                }
                t.Filter = null;
            }
            else if (!string.IsNullOrEmpty(filter) && filter != "Continue" && filter != "1" && filter != "None"
                && (filter != t.Filter || !LastingFilters.Contains(filter)))
            {
                t.Filter = filter;
                effects.Add(FilterText.TryGetValue(filter, out string text) ? text : "screen effect: " + filter);
            }

            if (e.effectSounds != null)
            {
                foreach (string sound in e.effectSounds)
                {
                    if (!string.IsNullOrEmpty(sound) && sound != "None")
                    {
                        effects.Add("sound: " + SoundText(sound, hidden));
                    }
                }
            }

            if (e.characterList != null)
            {
                foreach (LOR_XML.Character c in e.characterList)
                {
                    if (string.IsNullOrEmpty(c.name))
                    {
                        continue;
                    }
                    string who = CharacterName(c.name, hidden);
                    var notes = new List<string>();
                    if (c.activeEffect != null)
                    {
                        if (c.activeEffect.effect == CharacterActivate.VIBE)
                        {
                            notes.Add("shakes");
                        }
                        else if (!t.Present.Contains(c.name))
                        {
                            notes.Add(c.activeEffect.effect == CharacterActivate.FADE ? "fades in" : "enters");
                        }
                        t.Present.Add(c.name);
                    }
                    if (c.deactiveEffect != null)
                    {
                        notes.Add(c.deactiveEffect.effect == CharacterActivate.FADE ? "fades away" : "leaves");
                        t.Present.Remove(c.name);
                    }
                    string body = c.body ?? "";
                    t.Bodies.TryGetValue(c.name, out string before);
                    if (c.deactiveEffect == null && body != (before ?? "") && !(before == null && PlainBodies.Contains(body)))
                    {
                        // The body name is the game's internal sprite name (some misspelt, 'brid'), not a description: say so,
                        // so it isn't read as what the character looks like. The screenshot (image_id) shows that.
                        notes.Add(PlainBodies.Contains(body) ? "looks as usual again" : "changes appearance (sprite '" + body + "')");
                        capture = true;
                    }
                    t.Bodies[c.name] = body;
                    string emotion = EmotionText(c.emotion);
                    if (emotion != null)
                    {
                        notes.Add(emotion);
                    }
                    if (notes.Count > 0)
                    {
                        effects.Add(who + ": " + string.Join(", ", notes));
                    }
                }
            }
            return effects;
        }

        private static string EmotionText(string emotion)
        {
            switch (emotion)
            {
                case "EXCLAIN":
                    return "startled (!)";
                case "QUESTION":
                    return "puzzled (?)";
                case "DOT":
                    return "silent (…)";
                case "ANNOY":
                    return "annoyed";
                default:
                    return null;
            }
        }

        // ch1_RolandCut1 -> "roland cut", CH100_M_AngelaChange -> "angela change", Story_GiveInvitation -> "give invitation".
        private static string SoundText(string raw, HashSet<string> hidden)
        {
            string s = Regex.Replace(raw, @"^(?i:ch)\d+_", "");
            s = Regex.Replace(s, @"^(?:[A-Z]_|Story_)", "");
            s = Regex.Replace(s, @"[\d_\-]+$", "");
            s = Regex.Replace(s.Replace('_', ' '), @"(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant().Trim();
            foreach (string name in hidden)
            {
                // A sound named after a character the episode hides ('???') would give the name away.
                s = Regex.Replace(s, @"\b" + Regex.Escape(name.ToLowerInvariant()) + @"\b", "???");
            }
            return s.Length > 0 ? s : raw;
        }

        private static Dictionary<string, string> _englishNames;

        /// <summary>A character's name as the dialogue shows it: the effect files use the script's Korean model names.</summary>
        private static string CharacterName(string model, HashSet<string> hidden)
        {
            Dictionary<string, string> names = EnglishNames();
            int cut = model.IndexOf('_');
            if (!names.TryGetValue(model, out string name) && !(cut > 0 && names.TryGetValue(model.Substring(0, cut), out name)))
            {
                name = model;
            }
            if (hidden.Contains(name) || hidden.Contains(model))
            {
                // Named by the start of their speaker_identity, as the lines they speak carry it.
                return "??? (" + StoryTranscript.IdentityOf(hidden.Contains(name) ? name : model).Substring(0, 8) + ")";
            }
            return name;
        }

        /// <summary>Korean model name -> the English name it speaks under most often, from every loaded story.</summary>
        private static Dictionary<string, string> EnglishNames()
        {
            if (_englishNames != null)
            {
                return _englishNames;
            }
            var counts = new Dictionary<string, Dictionary<string, int>>();
            foreach (ScenarioRoot root in StorySerializer.chapters.Values)
            {
                foreach (Dialog d in root.groups.SelectMany(g => g.episodes).SelectMany(ep => ep.places).SelectMany(p => p.dialogs))
                {
                    if (string.IsNullOrEmpty(d.Model) || string.IsNullOrEmpty(d.Teller) || d.Teller.IndexOf('?') >= 0
                        || d.Teller == "Monologue" || d.Teller == "NONE")
                    {
                        continue;
                    }
                    if (!counts.TryGetValue(d.Model, out Dictionary<string, int> tellers))
                    {
                        counts[d.Model] = tellers = new Dictionary<string, int>();
                    }
                    tellers.TryGetValue(d.Teller, out int n);
                    tellers[d.Teller] = n + 1;
                }
            }
            _englishNames = counts.ToDictionary(kv => kv.Key, kv => kv.Value.OrderByDescending(x => x.Value).First().Key);
            return _englishNames;
        }

        /// <summary>
        /// The characters the current episode hides behind '???', by the names their speaker_identity is made from
        /// (StoryTranscript.SpeakerName: the English name from the voice file, else the Korean model name).
        /// </summary>
        private static HashSet<string> HiddenNames()
        {
            var hidden = new HashSet<string>();
            Episode ep = StorySerializer.curEpisode;
            if (ep == null)
            {
                return hidden;
            }
            foreach (Dialog d in ep.places.SelectMany(p => p.dialogs))
            {
                if (d.Teller != null && d.Teller.IndexOf('?') >= 0)
                {
                    string name = StoryTranscript.SpeakerName(d);
                    if (name != null)
                    {
                        hidden.Add(name);
                    }
                }
            }
            return hidden;
        }
    }
}

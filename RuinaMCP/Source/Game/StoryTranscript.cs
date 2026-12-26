using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using HarmonyLib;
using LOR_XML;
using RuinaMCP.Mcp;
using StoryScene;
using WorkParser;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Records each story segment as the game plays it: every line the conversation log receives
    /// (DialogLogManager.AddDialog, called as a line starts to show), the place shown at that moment, and the
    /// choices the log notes (AddExtraLog). The game's log has no places and is cleared when the next story starts
    /// (StoryManager.Initialize), so fast_forward_story and open_story_log read from here.
    /// </summary>
    internal static class StoryTranscript
    {
        /// <summary>One story segment: from StoryManager.Initialize to EndStory (or the next Initialize).</summary>
        public sealed class Session
        {
            public readonly List<object> Entries = new List<object>();
            public string LastPlace;
            public bool Ended;
            public readonly StoryEffects.Tracker Effects = new StoryEffects.Tracker();

            /// <summary>Set while fast_forward_story runs: lines worth a screenshot are queued in PendingCapture.</summary>
            public bool CaptureWanted;
            public JsonObject PendingCapture;
        }

        private static readonly Dictionary<DialogLogManager, StoryManager> StoryOfLog = new Dictionary<DialogLogManager, StoryManager>();
        /// <summary>What was recorded for a line as it started: the place on screen and its effects.</summary>
        private sealed class LineInfo
        {
            public string Place;
            public List<object> Effects;

            /// <summary>The transcript entry, when the line is worth a screenshot (a new background or appearance).</summary>
            public JsonObject CaptureEntry;
        }

        private static readonly ConditionalWeakTable<Dialog, LineInfo> InfoOf = new ConditionalWeakTable<Dialog, LineInfo>();

        private static readonly AccessTools.FieldRef<StoryManager, DialogLogManager> LogOf =
            AccessTools.FieldRefAccess<StoryManager, DialogLogManager>("dialogLogManager");

        private static readonly AccessTools.FieldRef<StoryManager, SceneEffect> EffectsOf =
            AccessTools.FieldRefAccess<StoryManager, SceneEffect>("effectDefinition");

        /// <summary>The segment playing now, or the last one; null before any story.</summary>
        public static Session Current { get; private set; }

        /// <summary>The line on screen now (the last one the log received), for the state's speaker_identity.</summary>
        public static Dialog CurrentDialog { get; private set; }

        public static void Install(Harmony harmony, Action<string> log)
        {
            try
            {
                // A prefix: Initialize shows the first line itself (InitDialogs), which must land in the new segment.
                harmony.Patch(AccessTools.Method(typeof(StoryManager), nameof(StoryManager.Initialize)),
                    prefix: new HarmonyMethod(typeof(StoryTranscript), nameof(Started)));
                harmony.Patch(AccessTools.Method(typeof(StoryManager), nameof(StoryManager.EndStory)),
                    prefix: new HarmonyMethod(typeof(StoryTranscript), nameof(Ending)),
                    postfix: new HarmonyMethod(typeof(StoryTranscript), nameof(Ended)));
                harmony.Patch(AccessTools.Method(typeof(DialogLogManager), nameof(DialogLogManager.AddDialog)),
                    postfix: new HarmonyMethod(typeof(StoryTranscript), nameof(LineAdded)));
                harmony.Patch(AccessTools.Method(typeof(DialogLogManager), nameof(DialogLogManager.AddExtraLog)),
                    postfix: new HarmonyMethod(typeof(StoryTranscript), nameof(ExtraAdded)));
            }
            catch (Exception e)
            {
                log("Story transcript: could not hook the story screen; fast_forward_story and the log's places and "
                    + "speaker identities won't work. " + e.Message);
            }
        }

        private static void Started(StoryManager __instance)
        {
            DialogLogManager log = LogOf(__instance);
            if (log != null)
            {
                StoryOfLog[log] = __instance;
            }
            if (Current != null)
            {
                Current.Ended = true;
            }
            Current = new Session();
            CurrentDialog = null;
        }

        // EndStory can start the next story before it returns (each prologue episode opens the next one this way,
        // GlobalGameManager.ShowPrologueStory), so by the postfix Current may be the new segment. Note which segment
        // is ending beforehand, or the new one would be marked as over and fast_forward_story would refuse it.
        private static void Ending(StoryManager __instance, out Session __state)
        {
            // EndStory at a branch only shows the choices (StorySelectOptionPopup); the story goes on after one.
            SceneEffect effects = EffectsOf(__instance);
            __state = effects != null && effects.storyBranch != StoryBranch.None ? null : Current;
        }

        private static void Ended(Session __state)
        {
            if (__state != null)
            {
                __state.Ended = true;
            }
        }

        private static void LineAdded(DialogLogManager __instance, Dialog _dialog)
        {
            if (Current == null || _dialog == null)
            {
                return;
            }
            string place = StoryOfLog.TryGetValue(__instance, out StoryManager story) && story != null ? Place(story) : "";
            List<object> effects;
            bool capture = false;
            try
            {
                effects = StoryEffects.Describe(story != null ? EffectsOf(story) : null, _dialog, Current.Effects, out capture);
            }
            catch (Exception e)
            {
                // A description the effect data can't support must not stop the story.
                UnityEngine.Debug.Log(Initializer.LogPrefix + "Story effects: " + e.Message);
                effects = new List<object>();
            }
            var info = new LineInfo { Place = place, Effects = effects };
            InfoOf.Remove(_dialog);
            InfoOf.Add(_dialog, info);
            if (place.Length > 0 && place != Current.LastPlace)
            {
                Current.Entries.Add(new JsonObject { { "location_changed", place } });
                Current.LastPlace = place;
            }
            JsonObject line = LineJson(_dialog);
            Current.Entries.Add(line);
            if (capture)
            {
                info.CaptureEntry = line;
                if (Current.CaptureWanted)
                {
                    Current.PendingCapture = line;
                }
            }
            CurrentDialog = _dialog;
        }

        private static void ExtraAdded(string text)
        {
            Current?.Entries.Add(new JsonObject { { "text", StateReader.Clean(text) }, { "choice", true } });
        }

        /// <summary>The place the story screen shows (StoryManager.ChangeDialog sets it per Place), or "".</summary>
        public static string Place(StoryManager story)
        {
            return story.txtCurPlace != null && story.txtCurPlace.isActiveAndEnabled ? StateReader.Clean(story.txtCurPlace.text) : "";
        }

        /// <summary>The place recorded for a line of the game's log, or null when it was shown before the hooks.</summary>
        public static string PlaceFor(Dialog d)
        {
            return d != null && InfoOf.TryGetValue(d, out LineInfo info) ? info.Place : null;
        }

        /// <summary>A log line: speaker, title and text as CharacterDialogLog shows them, plus speaker_identity.</summary>
        public static JsonObject LineJson(Dialog d)
        {
            var line = new JsonObject();
            // CharacterDialogLog.Init shows no name for a monologue; DisplayDialog none for NONE.
            if (d.Teller != "Monologue" && d.Teller != "NONE")
            {
                line["speaker"] = StateReader.Clean(d.Teller);
                if (!string.IsNullOrEmpty(d.Title))
                {
                    line["speaker_title"] = StateReader.Clean(d.Title);
                }
                string identity = SpeakerIdentity(d);
                if (identity != null)
                {
                    line["speaker_identity"] = identity;
                }
            }
            line["text"] = StateReader.Clean(d.Content);
            if (InfoOf.TryGetValue(d, out LineInfo info) && info.Effects.Count > 0)
            {
                line["effects"] = info.Effects;
            }
            return line;
        }

        // The voice file names the speaker after the episode: ch2_prol_ep1_walter1, ch8_Tiphereth_ep5_Iori_1-01,
        // ch3_Prol_ep1_katriel1_a-01. Some have the Korean name stripped (ch7_Black_ep1_____1): no match.
        private static readonly Regex VoiceName = new Regex(@"_ep\d+_+([A-Za-z]+)", RegexOptions.Compiled);

        /// <summary>
        /// For a speaker the game hides ('???', 'Yuna?'): the SHA-256 (hex) of their English name, taken from the
        /// line's voice file, else of the script's character model name (Korean). The same speaker gets the same
        /// hash across lines and stories without the name being shown. Null for a named speaker or no clue.
        /// </summary>
        public static string SpeakerIdentity(Dialog d)
        {
            if (d == null || d.Teller == null || d.Teller.IndexOf('?') < 0)
            {
                return null;
            }
            string name = SpeakerName(d);
            return name != null ? IdentityOf(name) : null;
        }

        /// <summary>The name a speaker_identity is made from: the voice file's English name, else the model name.</summary>
        public static string SpeakerName(Dialog d)
        {
            Match m = d.Voice != null ? VoiceName.Match(d.Voice) : Match.Empty;
            if (m.Success)
            {
                string raw = m.Groups[1].Value;
                return char.ToUpperInvariant(raw[0]) + raw.Substring(1).ToLowerInvariant();
            }
            if (!string.IsNullOrEmpty(d.Model) && d.Model.IndexOf('?') < 0 && d.Model != "자동재생")
            {
                return d.Model;
            }
            return null;
        }

        /// <summary>SHA-256 of a name, as lowercase hex.</summary>
        public static string IdentityOf(string name)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(name));
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                {
                    sb.Append(b.ToString("x2"));
                }
                return sb.ToString();
            }
        }

        /// <summary>The state's speaker_identity for the line on screen, or null.</summary>
        public static string IdentityOnScreen(StoryManager story)
        {
            Dialog d = CurrentDialog;
            if (d == null || story.txtCurDialog == null || StateReader.Clean(d.Teller) != StateReader.Clean(story.txtCurName?.text))
            {
                return null;
            }
            return SpeakerIdentity(d);
        }

        /// <summary>The state's effects for the line on screen, or null when it has none.</summary>
        public static List<object> EffectsOnScreen(StoryManager story)
        {
            Dialog d = CurrentDialog;
            if (d == null || StateReader.Clean(d.Teller) != StateReader.Clean(story.txtCurName?.text)
                || !InfoOf.TryGetValue(d, out LineInfo info) || info.Effects.Count == 0)
            {
                return null;
            }
            return info.Effects;
        }

        /// <summary>How long fast_forward_story lets a new background or sprite settle before its screenshot.</summary>
        private const float CaptureDelaySeconds = 1.2f;

        private const int CaptureWidth = 1280;

        private static readonly AccessTools.FieldRef<StoryManager, bool> FastOn =
            AccessTools.FieldRefAccess<StoryManager, bool>("_fastToggleOn");

        /// <summary>
        /// Return well inside a client's request timeout (the MCP SDKs' default is 60 s): a longer wait is cut off by
        /// the client and its result lost, while the game plays on. The agent calls again for the rest.
        /// </summary>
        private const float MaxSeconds = 45f;

        /// <summary>
        /// fast_forward_story as steps for MainThread.Poll: turn on the story screen's fast-forward (it clicks every
        /// 0.1 s, StoryManager.Update) and wait until the segment ends, the story shows choices, a popup or tutorial
        /// covers it, or MaxSeconds pass. Returns every entry of the segment, from its first line.
        /// </summary>
        public static Func<Step<JsonObject>> FastForwardSteps()
        {
            Session session = null;
            StoryManager story = null;
            bool turnedOn = false;
            float start = 0f;
            float pausedAt = -1f;
            return () =>
            {
                if (session == null)
                {
                    story = InputActions.ActiveStory();
                    // Called right after something starts a story (play_credenza_story, start_small_story), the story
                    // screen is still loading and the state reads busy. Refuse at once rather than wait, so the call's
                    // own time stays within MaxSeconds. A session that has ended is the previous story's, not this one's.
                    if (story == null || Current == null || Current.Ended || story.DiagInitaializing)
                    {
                        if (StateReader.CurrentAwaiting(out _) == "busy")
                        {
                            throw new ToolException("A story is still loading (awaiting is 'busy'): call wait_for_input, then fast_forward_story again.");
                        }
                        throw new ToolException("No story is playing.");
                    }
                    if (LogOf(story) != null && LogOf(story).IsLogOpened)
                    {
                        throw new ToolException("The conversation log is open, and the story waits under it: close_story_log first.");
                    }
                    if (GameWindows.StoryChoices(story) != null)
                    {
                        throw new ToolException("The story is showing choices (story.choices): choose_story_option.");
                    }
                    session = Current;
                    session.CaptureWanted = true;
                    // The line on screen when the call starts counts too.
                    session.PendingCapture = CurrentDialog != null && InfoOf.TryGetValue(CurrentDialog, out LineInfo shown)
                        && shown.CaptureEntry != null && !shown.CaptureEntry.ContainsKey("image_id") ? shown.CaptureEntry : null;
                    start = Time.realtimeSinceStartup;
                    if (!FastOn(story))
                    {
                        story.OnClickFastButton();
                        turnedOn = true;
                    }
                    return Step<JsonObject>.Wait;
                }
                string stopped = null;
                bool storyGone = story == null || !story.isActiveAndEnabled;
                if (session.Ended || Current != session || storyGone)
                {
                    stopped = "ended";
                }
                else if (GameWindows.StoryChoices(story) != null)
                {
                    stopped = "choices";
                }
                else if (Flow.PopupOpen() || Tutorials.ActivePanel() != null)
                {
                    stopped = "covered";
                }
                else if (Time.realtimeSinceStartup - start > MaxSeconds)
                {
                    stopped = "time_limit";
                }
                if (stopped == null && session.PendingCapture != null)
                {
                    // A new background or a changed sprite: pause, let it settle, keep a screenshot for get_image.
                    // This runs at the end of a frame (MainThread.Poll atEndOfFrame), as ScreenCapture needs.
                    if (pausedAt < 0f)
                    {
                        pausedAt = Time.realtimeSinceStartup;
                        if (FastOn(story))
                        {
                            story.OnClickFastButton();
                        }
                        return Step<JsonObject>.Wait;
                    }
                    if (Time.realtimeSinceStartup - pausedAt < CaptureDelaySeconds)
                    {
                        return Step<JsonObject>.Wait;
                    }
                    session.PendingCapture["image_id"] = ImageStore.Add(Screenshot.CaptureJpeg(CaptureWidth));
                    session.PendingCapture = null;
                    pausedAt = -1f;
                    if (!FastOn(story))
                    {
                        story.OnClickFastButton();
                    }
                    return Step<JsonObject>.Wait;
                }
                if (stopped == null)
                {
                    return Step<JsonObject>.Wait;
                }
                session.CaptureWanted = false;
                session.PendingCapture = null;
                // Leave fast-forward as it was before the call (turnedOn: it was off).
                if (!storyGone && Current == session && FastOn(story) == turnedOn)
                {
                    story.OnClickFastButton();
                }
                var result = new JsonObject { { "stopped", stopped }, { "lines", new List<object>(session.Entries) } };
                switch (stopped)
                {
                    case "ended":
                        result["next"] = "The story segment ended. Call wait_for_input: another story, a battle or a screen follows.";
                        break;
                    case "choices":
                        result["next"] = "The story shows choices (story.choices): choose_story_option.";
                        break;
                    case "covered":
                        result["next"] = "A popup or tutorial covers the story: answer it (see get_game_state), then call this again.";
                        break;
                    default:
                        result["next"] = "The story is still playing after " + (int)MaxSeconds + " s; call this again for the rest "
                            + "(it returns the whole segment again, from its first line).";
                        break;
                }
                return new Step<JsonObject>(result);
            };
        }
    }
}

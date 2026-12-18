using System;
using System.Collections.Generic;
using Opening;
using RuinaMCP.Mcp;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The opening movie's lyrics. The game shows a translated line of the song as a subtitle over the video
    /// (GameOpeningController.UpdateSubtitle, from listedSubtitles timed against videoPlayer.time); the video and
    /// the song themselves can't be reported, only these lines.
    /// </summary>
    internal static class OpeningMovie
    {
        /// <summary>
        /// Return well inside a client's request timeout (the MCP SDKs' default is 60 s): a longer wait is cut off by
        /// the client and its result lost, while the game plays on. The agent calls again for the rest.
        /// </summary>
        private const float MaxSeconds = 45f;

        /// <summary>The state's 'opening': the lyric on screen now, if any.</summary>
        public static JsonObject Read()
        {
            GameOpeningController opening = GameOpeningController.Instance;
            if (opening == null || !opening.IsEnabled)
            {
                return null;
            }
            var result = new JsonObject();
            // Before the video starts, the subtitle already holds the first line (PlayReady) and UpdateSubtitle,
            // which hides it until its time, hasn't run yet.
            if (opening.videoPlayer != null && opening.videoPlayer.isPlaying && opening.SubtitleText != null
                && opening.SubtitleText.enabled)
            {
                string lyric = StateReader.Clean(opening.SubtitleText.text);
                if (lyric.Length > 0)
                {
                    result["lyric"] = lyric;
                }
            }
            return result;
        }

        /// <summary>
        /// watch_opening as steps for MainThread.Poll: let the movie play to its end (or until something skips it,
        /// or MaxSeconds pass), then return every lyric line shown, with the video time it appeared at. Lines
        /// shown before the call count too: they come from the game's timed list, up to the furthest time played.
        /// </summary>
        public static Func<Step<JsonObject>> WatchSteps()
        {
            GameOpeningController opening = null;
            double reached = 0;
            float start = 0f;
            return () =>
            {
                if (opening == null)
                {
                    opening = GameOpeningController.Instance;
                    if (opening == null || !opening.IsEnabled)
                    {
                        throw new ToolException("The opening movie isn't playing.");
                    }
                    start = Time.realtimeSinceStartup;
                }
                // StopOpening rewinds the video to 0, so keep the furthest time seen while it plays.
                bool playing = opening != null && opening.IsEnabled;
                if (playing && opening.videoPlayer != null)
                {
                    reached = Math.Max(reached, opening.videoPlayer.time);
                }
                string stopped = null;
                if (!playing)
                {
                    stopped = "ended";
                }
                else if (Time.realtimeSinceStartup - start > MaxSeconds)
                {
                    stopped = "time_limit";
                }
                if (stopped == null)
                {
                    return Step<JsonObject>.Wait;
                }
                var lyrics = new List<object>();
                foreach (GameOpeningController.Subtitle line in opening.listedSubtitles)
                {
                    if (line.displayTime > reached)
                    {
                        continue;
                    }
                    string text = StateReader.Clean(Singleton<OpeningLyricsXmlList>.Instance.GetLyrics(line.id));
                    if (text.Length > 0)
                    {
                        lyrics.Add(new JsonObject { { "time", Math.Round(line.displayTime, 1) }, { "text", text } });
                    }
                }
                var result = new JsonObject { { "stopped", stopped }, { "lyrics", lyrics } };
                result["next"] = stopped == "ended"
                    ? "The opening movie is over. Call wait_for_input: the title menu follows."
                    : "The movie is still playing after " + (int)MaxSeconds + " s; call this again for the rest "
                        + "(it returns every line again, from the start).";
                return new Step<JsonObject>(result);
            };
        }
    }
}

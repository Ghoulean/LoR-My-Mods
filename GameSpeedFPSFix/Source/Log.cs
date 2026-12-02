using System;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Diagnostic logging to Player.log. Every line is stamped with the system wall-clock time, so the game's
    /// notion of time (Time.time, Time.deltaTime) can be compared with real elapsed time.
    /// </summary>
    internal static class Log
    {
        /// <summary>Set to false to silence the per-frame and per-state lines.</summary>
        public static readonly bool Verbose = true;

        private const string Prefix = "[GameSpeedFpsFix] ";

        private static readonly Stopwatch Wall = Stopwatch.StartNew();
        private static double _lastTickWallMs = -1;
        private static double _clashStartWallMs = -1;
        private static float _clashStartGameTime;

        public static void Info(string message)
        {
            Debug.Log(Prefix + Stamp() + " " + message);
        }

        public static void Error(string message)
        {
            Debug.LogError(Prefix + Stamp() + " " + message);
        }

        /// <summary>Unity time settings that decide whether game time can fall behind real time at low FPS.</summary>
        public static void TimeSettings(string context)
        {
            Info(context
                + " timeScale=" + F(Time.timeScale)
                + " maximumDeltaTime=" + F(Time.maximumDeltaTime)
                + " captureFramerate=" + Time.captureFramerate
                + " targetFrameRate=" + Application.targetFrameRate
                + " vSyncCount=" + QualitySettings.vSyncCount
                + " fixedDeltaTime=" + F(Time.fixedDeltaTime));
        }

        public static void ClashStart()
        {
            _clashStartWallMs = Wall.Elapsed.TotalMilliseconds;
            _clashStartGameTime = Time.time;
            _lastTickWallMs = -1;
            TimeSettings("Clash start.");
        }

        public static void ClashEnd(string how)
        {
            if (_clashStartWallMs < 0)
            {
                Info("Clash end (" + how + ") with no recorded start.");
                return;
            }
            double wallSec = (Wall.Elapsed.TotalMilliseconds - _clashStartWallMs) / 1000.0;
            float gameSec = Time.time - _clashStartGameTime;
            Info("Clash end (" + how + "). real=" + F(wallSec) + "s game=" + F(gameSec) + "s"
                + " game/real=" + (wallSec > 0 ? F(gameSec / wallSec) : "n/a"));
            _clashStartWallMs = -1;
        }

        /// <summary>
        /// One line per clash frame. realDt is measured with a Stopwatch between ticks. If deltaTime is smaller
        /// than realDt, Unity is clamping or scaling frame time, and the game runs in slow motion.
        /// </summary>
        public static void Tick(RencounterStateTimer timer, float elapsed, float deltaTime, bool pending, float carry)
        {
            if (!Verbose)
            {
                return;
            }
            double now = Wall.Elapsed.TotalMilliseconds;
            string realDt = _lastTickWallMs < 0 ? "n/a" : F((now - _lastTickWallMs) / 1000.0);
            _lastTickWallMs = now;
            Info("Tick realDt=" + realDt
                + " deltaTime=" + F(deltaTime)
                + " unscaledDt=" + F(Time.unscaledDeltaTime)
                + " timer=" + Describe(timer, elapsed)
                + " pending=" + pending + " carry=" + F(carry));
        }

        public static void Transition(string what, RencounterStateTimer timer, float elapsed, string extra)
        {
            if (!Verbose)
            {
                return;
            }
            Info(what + " timer=" + Describe(timer, elapsed) + (extra.Length > 0 ? " " + extra : ""));
        }

        /// <summary>System time, real ms since mod load, frame number, and Unity's scaled and unscaled clocks.</summary>
        private static string Stamp()
        {
            return DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)
                + " wall=" + F(Wall.Elapsed.TotalMilliseconds, "F1") + "ms"
                + " frame=" + Time.frameCount
                + " time=" + F(Time.time)
                + " unscaled=" + F(Time.unscaledTime)
                + " realtime=" + F(Time.realtimeSinceStartup);
        }

        private static string Describe(RencounterStateTimer timer, float elapsed)
        {
            return "#" + timer.GetHashCode().ToString("x8", CultureInfo.InvariantCulture)
                + "(started=" + timer.IsStart + " elapsed=" + F(elapsed) + "/" + F(timer.WaitingTime) + ")";
        }

        private static string F(double value, string format = "F4")
        {
            return value.ToString(format, CultureInfo.InvariantCulture);
        }
    }
}

using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Replacement entry points for the <see cref="RencounterStateTimer"/> calls made by
    /// <c>RencounterManager</c>'s clash state machine (wired in by <see cref="RedirectTimerCalls"/>).
    ///
    /// Vanilla behaviour: each state's handler checks <c>timer.IsEnd</c> (elapsed &gt;= W). When it is true,
    /// the handler switches state and calls <c>Reset()</c>, which discards the overshoot. The tick for that
    /// frame is also lost, because <c>Update</c> ticks the timer it captured before the handler ran, and
    /// that timer has now been reset. The next state only calls <c>Start()</c> on the following frame.
    /// So every state lasts W + overshoot + one frame, which is about W + 1.5 frames on average.
    ///
    /// This class keeps one virtual clock instead. Every frame's delta time goes either into the timer
    /// that is running or into a pending carry, which represents the time since the next state should
    /// ideally have started. When the next state starts, its timer is seeded with that carry. Over a whole
    /// clash, the time spent then matches the sum of the wait times, not a per-state count of frames.
    /// </summary>
    internal static class StateClock
    {
        /// <summary>Frames a carry may wait for the next state's Start() before it is dropped (safety valve).</summary>
        private const int MaxPendingFrames = 8;

        /// <summary>Upper bound on how much time one carry can hand to the next state (guards against hitches).</summary>
        private const float MaxCarry = 0.5f;

        private sealed class TimerInfo
        {
            public int StartedFrame = -1;

            /// <summary>
            /// The handler saw IsEnd == true on an earlier frame but did not transition, because it was held up
            /// by something that is not the timer (unit arrival, the movement coroutine, the dice UI init
            /// animation, waiting for player input...). That wait is real and must not become a carry.
            /// </summary>
            public bool HeldUp;
        }

        private static readonly ConditionalWeakTable<RencounterStateTimer, TimerInfo> Infos =
            new ConditionalWeakTable<RencounterStateTimer, TimerInfo>();

        private static readonly AccessTools.FieldRef<RencounterStateTimer, float> ElapsedRef =
            AccessTools.FieldRefAccess<RencounterStateTimer, float>("_elapsedTime");

        private static bool _pending;
        private static float _carry;
        private static int _pendingFrames;
        private static RencounterStateTimer _lastStarted;

        public static void Clear()
        {
            _pending = false;
            _carry = 0f;
            _pendingFrames = 0;
            _lastStarted = null;
        }

        public static bool IsHeldUp(RencounterStateTimer timer)
        {
            return Info(timer).HeldUp;
        }

        /// <summary>Called by <see cref="CatchUp"/> when a handler saw its timer ended but did not leave the state.</summary>
        public static void MarkHeldUp(RencounterStateTimer timer)
        {
            TimerInfo info = Info(timer);
            if (!info.HeldUp)
            {
                info.HeldUp = true;
                Log.Transition("HeldUp", timer, Elapsed(timer), "(catch-up)");
            }
        }

        /// <summary>Replaces <c>timer.Start()</c> inside the state handlers.</summary>
        public static void Start(RencounterStateTimer timer)
        {
            timer.Start();

            TimerInfo info = Info(timer);
            info.StartedFrame = Time.frameCount;
            info.HeldUp = false;
            _lastStarted = timer;

            float seeded = 0f;
            if (_pending)
            {
                float carry = Mathf.Min(_carry, MaxCarry);
                _pending = false;
                _carry = 0f;
                if (carry > 0f)
                {
                    timer.Tick(carry); // public API: adds to elapsed while started
                    seeded = carry;
                }
            }
            Log.Transition("Start", timer, Elapsed(timer), "seededCarry=" + seeded.ToString("F4"));
        }

        /// <summary>Replaces <c>timer.Reset()</c> inside the state handlers. A reset of a running timer is a state transition.</summary>
        public static void Reset(RencounterStateTimer timer)
        {
            if (timer.IsStart)
            {
                float overshoot = ElapsedRef(timer) - timer.WaitingTime;
                // Only a transition caused by the timer carries its overshoot. A transition caused by
                // anything else (input, arrival, coroutine end, no-delay mode) starts the clock at "now".
                _carry = (Info(timer).HeldUp || overshoot < 0f) ? 0f : overshoot;
                _pending = true;
                _pendingFrames = 0;
                Log.Transition("Reset", timer, Elapsed(timer),
                    "overshoot=" + overshoot.ToString("F4") + " heldUp=" + Info(timer).HeldUp + " carry=" + _carry.ToString("F4"));
            }
            timer.Reset();
        }

        /// <summary>
        /// Replaces <c>rencounterStateTimer.Tick(Time.deltaTime)</c> in <c>RencounterManager.Update</c>.
        /// It runs once per frame, after the state handler, whenever the clash state machine is advancing.
        /// </summary>
        public static void EndOfFrameTick(RencounterStateTimer captured, float deltaTime)
        {
            int frame = Time.frameCount;
            TimerInfo capturedInfo = Info(captured);

            // The handler saw this timer as ended and still did not leave the state, so it is waiting on something else.
            if (captured.IsStart && capturedInfo.StartedFrame != frame && captured.IsEnd && !capturedInfo.HeldUp)
            {
                capturedInfo.HeldUp = true;
                Log.Transition("HeldUp", captured, Elapsed(captured), "");
            }

            captured.Tick(deltaTime); // vanilla behaviour

            if (_pending)
            {
                // No state has claimed this frame yet: it belongs to the state that has not started.
                _carry += deltaTime;
                if (++_pendingFrames > MaxPendingFrames)
                {
                    Log.Info("Carry dropped after " + MaxPendingFrames + " frames with no Start(). carry=" + _carry.ToString("F4"));
                    _pending = false;
                    _carry = 0f;
                }
            }
            else if (_lastStarted != null && !ReferenceEquals(_lastStarted, captured) && _lastStarted.IsStart
                     && Info(_lastStarted).StartedFrame == frame)
            {
                // A handler chained straight into another state that started its timer this frame (no-delay
                // paths). Vanilla never ticks that timer this frame, so tick it here.
                _lastStarted.Tick(deltaTime);
            }

            Log.Tick(captured, Elapsed(captured), deltaTime, _pending, _carry);
        }

        private static TimerInfo Info(RencounterStateTimer t)
        {
            return Infos.GetValue(t, _ => new TimerInfo());
        }

        private static float Elapsed(RencounterStateTimer timer)
        {
            return ElapsedRef(timer);
        }
    }
}

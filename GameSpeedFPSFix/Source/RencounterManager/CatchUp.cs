using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using State = RencounterManager.RencounterState;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Lets one frame advance the clash state machine through several states.
    ///
    /// Vanilla <c>RencounterManager.Update</c> calls one state handler per frame. A state's setup (which calls
    /// <c>timer.Start()</c>) and its timer-driven exit (which calls <c>timer.Reset()</c>) each take a call, so
    /// every state lasts at least two frames, however short its wait time is. At low frame rates that
    /// minimum is much longer than the wait times (0-0.3 s), so clashes slow down with the frame rate.
    ///
    /// After vanilla Update has run, this postfix keeps calling the current state's handler while the state
    /// machine can move on without waiting for more time. That covers a state that has not set itself up
    /// yet, and a started timer that has already ended (seeded with the carry from <see cref="StateClock"/>).
    /// It stops as soon as a call makes no progress, which means the state is waiting on something else.
    /// </summary>
    [HarmonyPatch(typeof(RencounterManager), "Update")]
    internal static class CatchUp
    {
        /// <summary>Upper bound on extra handler calls per frame.</summary>
        private const int MaxSteps = 16;

        private static readonly AccessTools.FieldRef<RencounterManager, bool> IsRunningRef =
            AccessTools.FieldRefAccess<RencounterManager, bool>("_isRunning");
        private static readonly AccessTools.FieldRef<RencounterManager, bool> PauseRef =
            AccessTools.FieldRefAccess<RencounterManager, bool>("_bPause");
        private static readonly AccessTools.FieldRef<RencounterManager, bool> NoDelayRef =
            AccessTools.FieldRefAccess<RencounterManager, bool>("_bNoDelay");
        private static readonly AccessTools.FieldRef<RencounterManager, State> StateRef =
            AccessTools.FieldRefAccess<RencounterManager, State>("_curRencounterState");
        private static readonly AccessTools.FieldRef<RencounterManager, Dictionary<State, RencounterStateTimer>> TimersRef =
            AccessTools.FieldRefAccess<RencounterManager, Dictionary<State, RencounterStateTimer>>("_stateTimerDic");
        private static readonly AccessTools.FieldRef<RencounterManager, Queue<BattleCardBehaviourResult>> LibrarianQueueRef =
            AccessTools.FieldRefAccess<RencounterManager, Queue<BattleCardBehaviourResult>>("_librarianBehaviourResultQueue");
        private static readonly AccessTools.FieldRef<RencounterManager, Queue<BattleCardBehaviourResult>> EnemyQueueRef =
            AccessTools.FieldRefAccess<RencounterManager, Queue<BattleCardBehaviourResult>>("_enemyBehaviourResultQueue");

        /// <summary>The handlers vanilla Update dispatches to, minus EnableUI (see <see cref="CanStep"/>).</summary>
        private static readonly Dictionary<State, Action<RencounterManager, RencounterStateTimer>> Handlers = BuildHandlers();

        private static Dictionary<State, Action<RencounterManager, RencounterStateTimer>> BuildHandlers()
        {
            Dictionary<State, Action<RencounterManager, RencounterStateTimer>> handlers =
                new Dictionary<State, Action<RencounterManager, RencounterStateTimer>>();
            Add(handlers, State.MoveDice, "MoveDice");
            Add(handlers, State.PrintEnemyVanillaDice, "PrintEnemyVanillaDice");
            Add(handlers, State.PrintEnemyResultDice, "PrintEnemyResultDice");
            Add(handlers, State.WaitLibrarian, "WaitLibrarian");
            Add(handlers, State.PrintLibrarianVanillaDice, "PrintLibrarianVanillaDice");
            Add(handlers, State.PrintLibrarianResultDice, "PrintLibrarianResultDice");
            Add(handlers, State.MoveUnits, "MoveUnits");
            Add(handlers, State.PrintActivatedAbility, "PrintActivatedAbility");
            return handlers;
        }

        private static void Add(Dictionary<State, Action<RencounterManager, RencounterStateTimer>> handlers, State state, string name)
        {
            MethodInfo method = AccessTools.Method(typeof(RencounterManager), name);
            if (method == null)
            {
                Log.Info("RencounterManager." + name + " not found; catch-up disabled for that state.");
                return;
            }
            // Open-instance delegate: Harmony detours the method itself, so this calls the patched version.
            handlers[state] = AccessTools.MethodDelegate<Action<RencounterManager, RencounterStateTimer>>(method);
        }

        [HarmonyPostfix]
        private static void Postfix(RencounterManager __instance)
        {
            if (!IsRunningRef(__instance) || PauseRef(__instance)
                || SingletonBehavior<BattleCamManager>.Instance.stopFocusByRencounter)
            {
                return;
            }

            Dictionary<State, RencounterStateTimer> timers = TimersRef(__instance);
            for (int step = 1; step <= MaxSteps; step++)
            {
                if (!IsRunningRef(__instance))
                {
                    return;
                }
                State state = StateRef(__instance);
                if (!Handlers.TryGetValue(state, out Action<RencounterManager, RencounterStateTimer> handler)
                    || !timers.TryGetValue(state, out RencounterStateTimer timer)
                    || !CanStep(__instance, state, timer))
                {
                    return;
                }

                bool wasStarted = timer.IsStart;
                Log.Info("CatchUp step " + step + " state=" + state + " started=" + wasStarted);
                handler(__instance, timer);

                if (StateRef(__instance) == state && timer.IsStart == wasStarted)
                {
                    // No progress: the state is waiting on something other than its timer.
                    if (wasStarted && timer.IsEnd)
                    {
                        StateClock.MarkHeldUp(timer);
                    }
                    return;
                }
            }
            Log.Info("CatchUp hit the " + MaxSteps + "-step limit this frame.");
        }

        private static bool CanStep(RencounterManager manager, State state, RencounterStateTimer timer)
        {
            if (state == State.MoveDice)
            {
                // With an empty queue MoveDice calls EndRencounter, which adds Time.deltaTime on each call.
                Queue<BattleCardBehaviourResult> librarian = LibrarianQueueRef(manager);
                Queue<BattleCardBehaviourResult> enemy = EnemyQueueRef(manager);
                if (librarian == null || enemy == null || librarian.Count == 0 || enemy.Count == 0)
                {
                    return false;
                }
            }
            if (state == State.WaitLibrarian && timer.IsStart
                && (!manager.playAuto || manager.forbidAutoPlay || NoDelayRef(manager)))
            {
                // Waiting for the player's click; the handler restarts its timer every frame.
                return false;
            }
            if (!timer.IsStart)
            {
                // The state has not set itself up yet; vanilla would do that next frame.
                return true;
            }
            return timer.IsEnd && !StateClock.IsHeldUp(timer);
        }
    }
}

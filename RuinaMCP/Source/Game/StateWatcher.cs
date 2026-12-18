using System;
using RuinaMCP.Mcp;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The game state as an MCP resource, ruina://state, and the notification that replaces polling: while a client
    /// is subscribed to it and has the event stream open, each time the game settles into a new wait for the agent
    /// (the moment wait_for_input would return) the server sends notifications/resources/updated, with what the game
    /// waits for in _meta.
    /// </summary>
    internal static class StateWatcher
    {
        public const string StateUri = "ruina://state";

        private static McpServer _server;
        private static string _key;
        private static float _keySince;
        private static string _notifiedKey;
        private static bool _failed;
        private static float _lastCheck = -1;

        public static void Install(McpServer server)
        {
            _server = server;
            server.AddResource(StateUri, "Game state",
                "What get_game_state returns, whole. Subscribe to it (resources/subscribe) and keep the GET event stream "
                + "open to be told when the game starts waiting for the agent: notifications/resources/updated, with "
                + "_meta.awaiting and _meta.scene. Reading it doesn't change what changes_only states compare with.",
                "application/json",
                () => Json.Serialize(MainThread.Run(StateReader.Snapshot)));
        }

        /// <summary>Called every frame on the main thread. Costs nothing unless someone is listening.</summary>
        public static void Tick()
        {
            if (_server == null || !_server.IsWatched(StateUri))
            {
                _key = null;
                _notifiedKey = null;
                return;
            }
            float checkTime = Time.realtimeSinceStartup;
            if (_lastCheck >= 0 && checkTime - _lastCheck < Tools.CheckInterval)
            {
                return;
            }
            _lastCheck = checkTime;
            try
            {
                using IDisposable read = SceneObjects.Read();
                string awaiting = StateReader.CurrentAwaiting(out _);
                if (awaiting == "busy")
                {
                    // Waiting in the same way again after this (the next scene's assign_cards) is a new wait.
                    _key = null;
                    _notifiedKey = null;
                    return;
                }
                float now = Time.realtimeSinceStartup;
                string key = Tools.SettleKey(awaiting);
                if (key != _key)
                {
                    _key = key;
                    _keySince = now;
                    return;
                }
                if (key == _notifiedKey || now - _keySince < Tools.SteadySeconds)
                {
                    return;
                }
                _notifiedKey = key;
                _server.NotifyResourceUpdated(StateUri, new JsonObject { { "awaiting", awaiting }, { "scene", GameAccess.SceneName() } });
                _failed = false;
            }
            catch (Exception e)
            {
                // A screen half torn down can throw for a frame; say so once, not every frame.
                if (!_failed)
                {
                    _failed = true;
                    Initializer.Log("State watcher: " + e.Message);
                }
            }
        }
    }
}

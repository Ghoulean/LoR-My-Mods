using System;
using System.Globalization;
using RuinaMCP.Game;
using RuinaMCP.Mcp;
using UnityEngine;

namespace RuinaMCP
{
    public class Initializer : ModInitializer
    {
        public const string HarmonyId = "ghoulean.ruinamcp";
        public const string LogPrefix = "[RuinaMCP] ";
        public const string Version = "0.3.0";
        public const int DefaultPort = 47470;

        // Source/Api/ruina-mcp.api.json, embedded by the csproj under this name.
        private const string ApiResource = "RuinaMCP.api.json";

        private static HttpServer _http;

        public override void OnInitializeMod()
        {
            try
            {
                int port = ReadPort();
                MainThread.EnsureCreated();
                var harmony = new HarmonyLib.Harmony(HarmonyId);
                CombatLog.Install(harmony, Log);
                GameWindows.Install(harmony, Log);
                ScreenChange.Install(harmony, Log);
                StoryTranscript.Install(harmony, Log);
                BattleClicks.Install(harmony, Log);
                CombatQuotes.Install(harmony, Log);

                ApiSpec api = ApiSpec.LoadEmbedded(typeof(Initializer).Assembly, ApiResource);
                foreach (string warning in api.Warnings)
                {
                    Log("API file: " + warning);
                }
                var mcp = new McpServer("ruina-mcp", Version, api, Log);
                Tools.Register(mcp);
                mcp.Gate = Game.ScreenGate.Refusal;
                Game.ScreenGate.IsReadOnly = mcp.IsReadOnly;
                StateWatcher.Install(mcp);
                mcp.ReportUnbound();

                _http = new HttpServer(port, mcp.HandleHttp, Log);
                _http.Start();
                Application.quitting += OnQuitting;
                Log("Listening on http://127.0.0.1:" + port + "/mcp (MCP Streamable HTTP).");
            }
            catch (Exception e)
            {
                // Port in use, a game update renamed something, ...: the game keeps running without the server.
                Debug.LogError(LogPrefix + "Failed to start; the MCP server is off this session. " + e);
            }
        }

        // Set RUINA_MCP_PORT to move the server off the default port (for example, if another program uses it).
        private static int ReadPort()
        {
            string env = Environment.GetEnvironmentVariable("RUINA_MCP_PORT");
            if (!string.IsNullOrEmpty(env) && int.TryParse(env, NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) && port > 0 && port < 65536)
            {
                return port;
            }
            return DefaultPort;
        }

        private static void OnQuitting()
        {
            _http?.Stop();
        }

        internal static void Log(string message)
        {
            // Debug.Log is safe to call from the HTTP threads.
            Debug.Log(LogPrefix + message);
        }
    }
}

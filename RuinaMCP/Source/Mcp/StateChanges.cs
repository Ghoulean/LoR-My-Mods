using System.Collections.Generic;

namespace RuinaMCP.Mcp
{
    /// <summary>
    /// Hands out game states, and remembers the last one handed out so the next can be sent as only what changed
    /// (changes_only). The server serves one agent, so its baselines are shared by everyone. There is one per view (the
    /// parts of the state asked for): compared across views, the parts left out would look removed, and changes to
    /// parts the agent wasn't shown would go missing. Members that are already
    /// "since the last state" (the new combat log entries) are left out of the comparison and always sent whole.
    /// </summary>
    public static class StateChanges
    {
        private static readonly HashSet<string> AlwaysWhole = new HashSet<string> { "combat_log_since_last_state", "combat_log_note" };

        private static readonly object Lock = new object();
        private static readonly Dictionary<string, JsonObject> Last = new Dictionary<string, JsonObject>();

        /// <summary>
        /// The state to return: whole, or with changesOnly the members that changed since the last state returned
        /// in the same view
        /// (see JsonDiff), under "changes", with scene and awaiting always given. Either way it becomes the baseline.
        /// </summary>
        public static JsonObject Deliver(JsonObject state, bool changesOnly, string view)
        {
            // As plain JSON, so it compares the way it's sent.
            var current = (JsonObject)Json.Parse(Json.Serialize(state));
            var compared = new JsonObject();
            var whole = new JsonObject();
            foreach (KeyValuePair<string, object> kv in current)
            {
                (AlwaysWhole.Contains(kv.Key) ? whole : compared)[kv.Key] = kv.Value;
            }
            JsonObject previous;
            lock (Lock)
            {
                Last.TryGetValue(view, out previous);
                Last[view] = compared;
            }
            if (!changesOnly)
            {
                return state;
            }
            if (previous == null)
            {
                current["full"] = true;
                current["note"] = "No earlier state with the same include and page_text to compare with, so this is the whole state.";
                return current;
            }
            // scene and awaiting are always given at the top, so they're left out of 'changes'.
            JsonObject changes = JsonDiff.Diff(WithoutTop(previous), WithoutTop(compared));
            var result = new JsonObject
            {
                { "scene", compared["scene"] },
                { "awaiting", compared["awaiting"] },
                { "changes", changes ?? new JsonObject() },
            };
            if (changes == null)
            {
                result["unchanged"] = true;
            }
            foreach (KeyValuePair<string, object> kv in whole)
            {
                result[kv.Key] = kv.Value;
            }
            return result;
        }

        private static JsonObject WithoutTop(JsonObject state)
        {
            var result = new JsonObject();
            foreach (KeyValuePair<string, object> kv in state)
            {
                if (kv.Key != "scene" && kv.Key != "awaiting")
                {
                    result[kv.Key] = kv.Value;
                }
            }
            return result;
        }

        /// <summary>Forgets the baselines, so the next changes_only state is whole (for tests).</summary>
        public static void Reset()
        {
            lock (Lock)
            {
                Last.Clear();
            }
        }
    }
}

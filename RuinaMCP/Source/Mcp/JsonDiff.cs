using System;
using System.Collections.Generic;

namespace RuinaMCP.Mcp
{
    /// <summary>
    /// What changed between two JSON values, as a JSON Merge Patch (RFC 7396): an object lists only the members that
    /// changed, with null for a member that was removed (or became null: a merge patch can't tell them apart, and a
    /// reader of the state treats them alike); any other changed value is given whole. One extension keeps
    /// lists of units and pages small: an array whose items are all objects carrying one of <see cref="ItemKeys"/>
    /// (with distinct values) is patched item by item. Its patch is an object {"items": [...]}: each changed or new
    /// item as its key plus the members that changed, {key: value, "removed": true} for an item that's gone, and
    /// "order" (the keys in their new order) when the order changed. Works on parsed JSON.
    /// </summary>
    public static class JsonDiff
    {
        /// <summary>Item keys, in order of preference: unit ids, page handles, speed dice.</summary>
        public static readonly string[] ItemKeys = { "id", "handle", "die" };

        /// <summary>Marks an unchanged value; never returned from <see cref="Diff"/>.</summary>
        private static readonly object Same = new object();

        /// <summary>The patch from before to after, or null if they are equal.</summary>
        public static JsonObject Diff(JsonObject before, JsonObject after)
        {
            object patch = DiffValue(before, after);
            return ReferenceEquals(patch, Same) ? null : (JsonObject)patch;
        }

        private static object DiffValue(object before, object after)
        {
            if (before is JsonObject a && after is JsonObject b)
            {
                var patch = new JsonObject();
                foreach (KeyValuePair<string, object> kv in b)
                {
                    object child = a.ContainsKey(kv.Key) ? DiffValue(a[kv.Key], kv.Value) : kv.Value;
                    if (!ReferenceEquals(child, Same))
                    {
                        patch[kv.Key] = child;
                    }
                }
                foreach (KeyValuePair<string, object> kv in a)
                {
                    if (!b.ContainsKey(kv.Key))
                    {
                        patch[kv.Key] = null;
                    }
                }
                return patch.Count == 0 ? Same : patch;
            }
            if (before is List<object> la && after is List<object> lb)
            {
                string key = ItemKey(la, lb);
                if (key != null)
                {
                    return DiffItems(key, la, lb);
                }
                return DeepEquals(la, lb) ? Same : after;
            }
            return DeepEquals(before, after) ? Same : after;
        }

        /// <summary>The key both lists' items are identified by, or null if they can't be patched item by item.</summary>
        private static string ItemKey(List<object> a, List<object> b)
        {
            if (a.Count == 0 && b.Count == 0)
            {
                return null;
            }
            foreach (string key in ItemKeys)
            {
                if (HasDistinctKey(a, key) && HasDistinctKey(b, key))
                {
                    return key;
                }
            }
            return null;
        }

        private static bool HasDistinctKey(List<object> list, string key)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (object item in list)
            {
                if (!(item is JsonObject obj) || obj[key] == null || !seen.Add(Json.Serialize(obj[key])))
                {
                    return false;
                }
            }
            return true;
        }

        private static object DiffItems(string key, List<object> before, List<object> after)
        {
            var old = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            var oldOrder = new List<string>();
            foreach (JsonObject item in before)
            {
                string k = Json.Serialize(item[key]);
                old[k] = item;
                oldOrder.Add(k);
            }
            var items = new List<object>();
            var newOrder = new List<string>();
            var order = new List<object>();
            foreach (JsonObject item in after)
            {
                string k = Json.Serialize(item[key]);
                newOrder.Add(k);
                order.Add(item[key]);
                if (!old.TryGetValue(k, out JsonObject was))
                {
                    items.Add(item);
                    continue;
                }
                old.Remove(k);
                object patch = DiffValue(was, item);
                if (!ReferenceEquals(patch, Same))
                {
                    var entry = new JsonObject { { key, item[key] } };
                    foreach (KeyValuePair<string, object> kv in (JsonObject)patch)
                    {
                        entry[kv.Key] = kv.Value;
                    }
                    items.Add(entry);
                }
            }
            foreach (JsonObject gone in before)
            {
                if (old.ContainsKey(Json.Serialize(gone[key])))
                {
                    items.Add(new JsonObject { { key, gone[key] }, { "removed", true } });
                }
            }
            oldOrder.RemoveAll(k => old.ContainsKey(k));
            List<string> keptNewOrder = newOrder.FindAll(k => oldOrder.Contains(k));
            bool reordered = !SameSequence(oldOrder, keptNewOrder) || (items.Count > 0 && !NewItemsAtEnd(newOrder, oldOrder));
            if (items.Count == 0 && !reordered)
            {
                return Same;
            }
            var result = new JsonObject { { "items", items } };
            if (reordered)
            {
                result["order"] = order;
            }
            return result;
        }

        private static bool SameSequence(List<string> a, List<string> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>True when every item that's new comes after all the kept ones, so appending them keeps the order.</summary>
        private static bool NewItemsAtEnd(List<string> newOrder, List<string> kept)
        {
            bool seenNew = false;
            foreach (string k in newOrder)
            {
                bool isNew = !kept.Contains(k);
                if (!isNew && seenNew)
                {
                    return false;
                }
                seenNew |= isNew;
            }
            return true;
        }

        public static bool DeepEquals(object a, object b)
        {
            return Json.Serialize(a) == Json.Serialize(b);
        }
    }
}

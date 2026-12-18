using System;
using System.Collections.Generic;

namespace RuinaMCP.Mcp
{
    /// <summary>
    /// Checks a tool's result against its outputSchema. MCP clients may validate structuredContent against the schema
    /// and reject a mismatch, so the server checks it first and logs any mismatch; that way a schema that disagrees
    /// with the code shows up in Player.log. Covers the keywords in <see cref="Keywords"/>. Works on parsed JSON
    /// (JsonObject, List&lt;object&gt;, string, double, bool, null).
    /// </summary>
    public static class OutputSchema
    {
        public static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "type", "properties", "required", "additionalProperties", "items", "enum", "description", "title",
            "$ref", "$defs",
        };

        private const string DefsPrefix = "#/$defs/";

        /// <summary>The definition name in a "#/$defs/name" reference, or null for any other reference.</summary>
        public static string DefName(string reference)
        {
            return reference != null && reference.StartsWith(DefsPrefix, StringComparison.Ordinal) && reference.Length > DefsPrefix.Length
                ? reference.Substring(DefsPrefix.Length)
                : null;
        }

        /// <summary>
        /// The schema a node stands for: a {"$ref": "#/$defs/name"} node is replaced by the root's definition, with
        /// the node's other keys (such as a description) laid over it. Throws on a reference the root doesn't define.
        /// </summary>
        public static JsonObject Deref(JsonObject root, JsonObject node)
        {
            for (int depth = 0; node["$ref"] is string reference; depth++)
            {
                string name = DefName(reference);
                if (depth > 32 || name == null || !(root["$defs"] is JsonObject defs) || !(defs[name] is JsonObject target))
                {
                    throw new FormatException("Can't resolve the $ref '" + reference + "'.");
                }
                var merged = new JsonObject();
                foreach (KeyValuePair<string, object> kv in target)
                {
                    merged[kv.Key] = kv.Value;
                }
                foreach (KeyValuePair<string, object> kv in node)
                {
                    if (kv.Key != "$ref")
                    {
                        merged[kv.Key] = kv.Value;
                    }
                }
                node = merged;
            }
            return node;
        }

        /// <summary>Every place the value disagrees with the schema, as "path: problem". Empty if it conforms.</summary>
        public static List<string> Check(JsonObject schema, object value)
        {
            var problems = new List<string>();
            Check(schema, schema, value, "$", problems);
            return problems;
        }

        private static void Check(JsonObject root, JsonObject schema, object value, string path, List<string> problems)
        {
            schema = Deref(root, schema);
            if (schema["type"] != null && !TypeMatches(schema["type"], value))
            {
                problems.Add(path + ": expected " + Json.Serialize(schema["type"]) + ", got " + TypeName(value));
                return;
            }
            if (schema["enum"] is List<object> allowed && !allowed.Exists(a => Equals(a, value)))
            {
                problems.Add(path + ": " + Json.Serialize(value) + " is not one of " + Json.Serialize(allowed));
            }
            if (value is JsonObject obj)
            {
                JsonObject properties = schema["properties"] as JsonObject ?? new JsonObject();
                if (schema["required"] is List<object> required)
                {
                    foreach (object name in required)
                    {
                        if (!obj.ContainsKey((string)name))
                        {
                            problems.Add(path + ": missing required '" + name + "'");
                        }
                    }
                }
                foreach (KeyValuePair<string, object> kv in obj)
                {
                    if (properties[kv.Key] is JsonObject propertySchema)
                    {
                        Check(root, propertySchema, kv.Value, path + "." + kv.Key, problems);
                    }
                    else if (schema["additionalProperties"] is JsonObject extra)
                    {
                        Check(root, extra, kv.Value, path + "." + kv.Key, problems);
                    }
                    else if (Equals(schema["additionalProperties"], false))
                    {
                        problems.Add(path + ": unexpected property '" + kv.Key + "'");
                    }
                }
            }
            else if (value is List<object> list && schema["items"] is JsonObject itemSchema)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    Check(root, itemSchema, list[i], path + "[" + i + "]", problems);
                }
            }
        }

        private static bool TypeMatches(object type, object value)
        {
            if (type is List<object> types)
            {
                return types.Exists(t => TypeMatches(t, value));
            }
            switch (type as string)
            {
                case "object":
                    return value is JsonObject;
                case "array":
                    return value is List<object>;
                case "string":
                    return value is string;
                case "boolean":
                    return value is bool;
                case "number":
                    return value is double;
                case "integer":
                    return value is double d && d == Math.Floor(d);
                case "null":
                    return value == null;
                default:
                    return true;
            }
        }

        private static string TypeName(object value)
        {
            switch (value)
            {
                case null:
                    return "null";
                case JsonObject _:
                    return "object";
                case List<object> _:
                    return "array";
                case string _:
                    return "string";
                case bool _:
                    return "boolean";
                default:
                    return "number";
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace RuinaMCP.Mcp
{
    /// <summary>
    /// The server's API, read from a JSON file instead of being written in code: the instructions sent on initialize
    /// and each tool as MCP's tools/list describes it (name, description, annotations, inputSchema). Code only binds a
    /// handler to each tool name (McpServer.Bind), so the interface can be read, reviewed and changed in one place.
    /// </summary>
    public sealed class ApiSpec
    {
        public readonly string Instructions;
        public readonly List<JsonObject> Tools = new List<JsonObject>();

        /// <summary>Problems that don't stop the server, such as schema keywords the validator ignores.</summary>
        public readonly List<string> Warnings = new List<string>();

        private ApiSpec(string instructions)
        {
            Instructions = instructions;
        }

        public static ApiSpec LoadEmbedded(Assembly assembly, string resourceName)
        {
            using (Stream stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("The API file '" + resourceName + "' is not embedded in " + assembly.GetName().Name + ".");
                }
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    return Parse(reader.ReadToEnd());
                }
            }
        }

        /// <summary>Reads and checks the API file. Throws FormatException if a tool can't be served as written.</summary>
        public static ApiSpec Parse(string json)
        {
            if (!(Json.Parse(json) is JsonObject root))
            {
                throw new FormatException("The API file must be a JSON object.");
            }
            var spec = new ApiSpec(root["instructions"] as string ?? "");
            if (!(root["tools"] is List<object> tools))
            {
                throw new FormatException("The API file needs a 'tools' array.");
            }
            JsonObject defs = root["$defs"] as JsonObject ?? new JsonObject();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (object entry in tools)
            {
                if (!(entry is JsonObject tool) || !(tool["name"] is string name) || name.Length == 0)
                {
                    throw new FormatException("Every tool in the API file needs a 'name'.");
                }
                if (!names.Add(name))
                {
                    throw new FormatException("Tool '" + name + "' is defined twice in the API file.");
                }
                if (!(tool["description"] is string))
                {
                    throw new FormatException("Tool '" + name + "' needs a 'description'.");
                }
                if (!(tool["inputSchema"] is JsonObject schema) || !Equals(schema["type"], "object"))
                {
                    throw new FormatException("Tool '" + name + "' needs an 'inputSchema' of type object.");
                }
                InlineArguments(root, schema);
                CheckKeywords(schema, name + ".inputSchema", SchemaValidator.Keywords, spec.Warnings);
                if (tool["outputSchema"] is JsonObject output)
                {
                    // Shared pieces of schema live in the file's top-level "$defs" and are referenced as
                    // {"$ref": "#/$defs/name"}. Each served schema carries its own "$defs" with the pieces it uses,
                    // so it stands alone and a piece used twice in it is still sent once.
                    output = WithDefs(output, defs, name);
                    tool["outputSchema"] = output;
                    // MCP requires an outputSchema to describe an object (structuredContent is a JSON object).
                    if (!Equals(OutputSchema.Deref(output, output)["type"], "object"))
                    {
                        throw new FormatException("Tool '" + name + "': 'outputSchema' must be of type object.");
                    }
                    // The spec's Tool type also wants "type": "object" at the schema's root, and SDK clients reject a
                    // tools/list where a root is only a "$ref" (the MCP Python SDK refuses the whole list). Beside a
                    // $ref it restates what the reference already says.
                    output["type"] = "object";
                    CheckKeywords(output, name + ".outputSchema", OutputSchema.Keywords, spec.Warnings);
                }
                else if (tool["outputSchema"] != null)
                {
                    throw new FormatException("Tool '" + name + "': 'outputSchema' must be an object.");
                }
                spec.Tools.Add(tool);
            }
            return spec;
        }

        /// <summary>
        /// Replaces arguments that are a {"$ref": "#/$defs/name"} (ones several tools share) by their definition: the
        /// validator knows no references, and not every client resolves them in an inputSchema.
        /// </summary>
        private static void InlineArguments(JsonObject root, JsonObject schema)
        {
            if (!(schema["properties"] is JsonObject properties))
            {
                return;
            }
            var inlined = new JsonObject();
            foreach (KeyValuePair<string, object> argument in properties)
            {
                inlined[argument.Key] = argument.Value is JsonObject node ? OutputSchema.Deref(root, node) : argument.Value;
            }
            schema["properties"] = inlined;
        }

        /// <summary>
        /// The schema with a "$defs" holding every definition it refers to, directly or through other definitions.
        /// Throws if a $ref names a definition the file doesn't have.
        /// </summary>
        private static JsonObject WithDefs(JsonObject schema, JsonObject defs, string tool)
        {
            var used = new JsonObject();
            var pending = new List<object> { schema };
            while (pending.Count > 0)
            {
                object node = pending[pending.Count - 1];
                pending.RemoveAt(pending.Count - 1);
                if (node is List<object> list)
                {
                    pending.AddRange(list);
                    continue;
                }
                if (!(node is JsonObject obj))
                {
                    continue;
                }
                if (obj["$ref"] is string reference)
                {
                    string defName = OutputSchema.DefName(reference);
                    if (defName == null || !(defs[defName] is JsonObject target))
                    {
                        throw new FormatException("Tool '" + tool + "' has a $ref to '" + reference + "', which isn't in the file's $defs.");
                    }
                    if (!used.ContainsKey(defName))
                    {
                        used[defName] = target;
                        pending.Add(target);
                    }
                }
                foreach (KeyValuePair<string, object> kv in obj)
                {
                    pending.Add(kv.Value);
                }
            }
            if (used.Count == 0)
            {
                return schema;
            }
            var result = new JsonObject();
            foreach (KeyValuePair<string, object> kv in schema)
            {
                result[kv.Key] = kv.Value;
            }
            result["$defs"] = used;
            return result;
        }

        private static void CheckKeywords(JsonObject schema, string path, HashSet<string> keywords, List<string> warnings)
        {
            foreach (KeyValuePair<string, object> kv in schema)
            {
                if (!keywords.Contains(kv.Key))
                {
                    warnings.Add(path + ": '" + kv.Key + "' is not checked by the server.");
                }
            }
            if (schema["properties"] is JsonObject properties)
            {
                foreach (KeyValuePair<string, object> property in properties)
                {
                    if (property.Value is JsonObject child)
                    {
                        CheckKeywords(child, path + "." + property.Key, keywords, warnings);
                    }
                }
            }
            if (schema["$defs"] is JsonObject schemaDefs)
            {
                foreach (KeyValuePair<string, object> def in schemaDefs)
                {
                    if (def.Value is JsonObject child)
                    {
                        CheckKeywords(child, path + ".$defs." + def.Key, keywords, warnings);
                    }
                }
            }
            if (schema["items"] is JsonObject items)
            {
                CheckKeywords(items, path + "[]", keywords, warnings);
            }
            if (schema["additionalProperties"] is JsonObject extra)
            {
                CheckKeywords(extra, path + "{}", keywords, warnings);
            }
        }
    }
}

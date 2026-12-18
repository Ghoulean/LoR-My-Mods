using System;
using System.Collections.Generic;
using System.Globalization;

namespace RuinaMCP.Mcp
{
    /// <summary>
    /// Checks tool arguments against a tool's inputSchema before its handler runs, and fills in 'default' values, so
    /// handlers can rely on the API file instead of each re-checking its arguments. Covers the subset of JSON Schema
    /// listed in <see cref="Keywords"/>; ApiSpec reports any other keyword at startup, since it would be ignored here.
    /// Lenient where MCP clients often are: integer-valued numbers sent as strings pass as numbers, numbers pass as
    /// strings (ids are often sent unquoted), and null counts as absent.
    /// </summary>
    public static class SchemaValidator
    {
        public static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "type", "properties", "required", "additionalProperties", "items", "enum", "minimum", "maximum",
            "minLength", "minItems", "maxItems", "default", "description", "title",
        };

        /// <summary>Validated copy of the arguments, with defaults filled in. Throws ToolException if they don't match.</summary>
        public static JsonObject Apply(JsonObject schema, JsonObject args)
        {
            return (JsonObject)Check(schema, args ?? new JsonObject(), "");
        }

        private static object Check(JsonObject schema, object value, string path)
        {
            string type = schema["type"] as string;
            object v = Coerce(type, value, path);

            if (schema["enum"] is List<object> allowed && !allowed.Exists(a => Equals(a, v)))
            {
                throw Fail(path, "must be one of: " + string.Join(", ", allowed.ConvertAll(a => Convert.ToString(a, CultureInfo.InvariantCulture))));
            }

            switch (type)
            {
                case "object":
                    return CheckObject(schema, (JsonObject)v, path);
                case "array":
                    return CheckArray(schema, (List<object>)v, path);
                case "string":
                    if (schema["minLength"] is double minLength && ((string)v).Length < minLength)
                    {
                        throw Fail(path, minLength <= 1 ? "must not be empty" : "must be at least " + minLength + " characters");
                    }
                    return v;
                case "integer":
                case "number":
                    double d = (double)v;
                    if (schema["minimum"] is double min && d < min)
                    {
                        throw Fail(path, "must be at least " + Format(min));
                    }
                    if (schema["maximum"] is double max && d > max)
                    {
                        throw Fail(path, "must be at most " + Format(max));
                    }
                    return v;
                default:
                    return v;
            }
        }

        private static JsonObject CheckObject(JsonObject schema, JsonObject obj, string path)
        {
            JsonObject properties = schema["properties"] as JsonObject ?? new JsonObject();
            var result = new JsonObject();
            foreach (KeyValuePair<string, object> property in properties)
            {
                var propertySchema = (JsonObject)property.Value;
                if (obj[property.Key] != null)
                {
                    result[property.Key] = Check(propertySchema, obj[property.Key], Child(path, property.Key));
                }
                else if (propertySchema.ContainsKey("default"))
                {
                    result[property.Key] = propertySchema["default"];
                }
            }
            if (schema["required"] is List<object> required)
            {
                foreach (object name in required)
                {
                    if (result[(string)name] == null)
                    {
                        throw Fail(Child(path, (string)name), "is required");
                    }
                }
            }
            if (Equals(schema["additionalProperties"], false))
            {
                foreach (KeyValuePair<string, object> given in obj)
                {
                    if (!properties.ContainsKey(given.Key))
                    {
                        var names = new List<string>();
                        foreach (KeyValuePair<string, object> p in properties)
                        {
                            names.Add(p.Key);
                        }
                        string where = path.Length == 0 ? "This tool" : "'" + path + "'";
                        throw new ToolException("Unknown argument '" + Child(path, given.Key) + "'. " + where
                            + (names.Count == 0 ? " takes no arguments." : " takes: " + string.Join(", ", names) + "."));
                    }
                }
            }
            return result;
        }

        private static List<object> CheckArray(JsonObject schema, List<object> list, string path)
        {
            if (schema["minItems"] is double minItems && list.Count < minItems)
            {
                throw Fail(path, minItems <= 1 ? "must not be empty" : "needs at least " + minItems + " entries");
            }
            if (schema["maxItems"] is double maxItems && list.Count > maxItems)
            {
                throw Fail(path, "takes at most " + maxItems + " entries");
            }
            if (!(schema["items"] is JsonObject itemSchema))
            {
                return list;
            }
            var result = new List<object>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                result.Add(Check(itemSchema, list[i], path + "[" + i + "]"));
            }
            return result;
        }

        private static object Coerce(string type, object value, string path)
        {
            switch (type)
            {
                case "object":
                    if (value is JsonObject)
                    {
                        return value;
                    }
                    throw Fail(path, "must be an object");
                case "array":
                    if (value is List<object>)
                    {
                        return value;
                    }
                    throw Fail(path, "must be an array");
                case "string":
                    if (value is string)
                    {
                        return value;
                    }
                    if (value is double n)
                    {
                        return Format(n);
                    }
                    throw Fail(path, "must be a string");
                case "boolean":
                    if (value is bool)
                    {
                        return value;
                    }
                    if (value is string s && (s == "true" || s == "false"))
                    {
                        return s == "true";
                    }
                    throw Fail(path, "must be true or false");
                case "integer":
                    if (ToNumber(value, out double i) && i == Math.Floor(i) && Math.Abs(i) <= int.MaxValue)
                    {
                        return i;
                    }
                    throw Fail(path, "must be an integer");
                case "number":
                    if (ToNumber(value, out double d))
                    {
                        return d;
                    }
                    throw Fail(path, "must be a number");
                default:
                    return value;
            }
        }

        private static bool ToNumber(object value, out double number)
        {
            if (value is double d && !double.IsNaN(d) && !double.IsInfinity(d))
            {
                number = d;
                return true;
            }
            if (value is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
                && !double.IsNaN(number) && !double.IsInfinity(number))
            {
                return true;
            }
            number = 0;
            return false;
        }

        private static string Format(double d)
        {
            return d == Math.Floor(d) && Math.Abs(d) < 1e15
                ? ((long)d).ToString(CultureInfo.InvariantCulture)
                : d.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string Child(string path, string name)
        {
            return path.Length == 0 ? name : path + "." + name;
        }

        private static ToolException Fail(string path, string problem)
        {
            return new ToolException(path.Length == 0 ? "The arguments " + problem + "." : "Argument '" + path + "' " + problem + ".");
        }
    }
}

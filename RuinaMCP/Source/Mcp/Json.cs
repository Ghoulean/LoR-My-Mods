using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RuinaMCP.Mcp
{
    /// <summary>
    /// A JSON object that keeps its keys in insertion order, so tool output reads top-down the way it was built.
    /// </summary>
    public sealed class JsonObject : IEnumerable<KeyValuePair<string, object>>
    {
        private readonly List<KeyValuePair<string, object>> _entries = new List<KeyValuePair<string, object>>();
        private readonly Dictionary<string, int> _index = new Dictionary<string, int>(StringComparer.Ordinal);

        public object this[string key]
        {
            get
            {
                return _index.TryGetValue(key, out int i) ? _entries[i].Value : null;
            }
            set
            {
                if (_index.TryGetValue(key, out int i))
                {
                    _entries[i] = new KeyValuePair<string, object>(key, value);
                }
                else
                {
                    _index[key] = _entries.Count;
                    _entries.Add(new KeyValuePair<string, object>(key, value));
                }
            }
        }

        public int Count
        {
            get
            {
                return _entries.Count;
            }
        }

        // Collection-initializer support: new JsonObject { { "a", 1 }, { "b", 2 } }.
        public void Add(string key, object value)
        {
            this[key] = value;
        }

        public bool ContainsKey(string key)
        {
            return _index.ContainsKey(key);
        }

        public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
        {
            return _entries.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    /// <summary>
    /// Minimal JSON reader and writer. The game ships no JSON library that handles arbitrary objects (Unity's
    /// JsonUtility only maps fixed classes), and MCP's JSON-RPC messages are small, so a hand-written one is enough.
    /// Parsed values are JsonObject, List&lt;object&gt;, string, double, bool or null.
    /// </summary>
    public static class Json
    {
        public static object Parse(string text)
        {
            var parser = new Parser(text);
            parser.SkipWhitespace();
            object value = parser.ReadValue();
            parser.SkipWhitespace();
            if (!parser.AtEnd)
            {
                throw new FormatException("Unexpected trailing characters at position " + parser.Position);
            }
            return value;
        }

        public static string Serialize(object value, bool pretty = false)
        {
            var sb = new StringBuilder();
            Write(sb, value, pretty, 0);
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, object value, bool pretty, int depth)
        {
            switch (value)
            {
                case null:
                    sb.Append("null");
                    return;
                case string s:
                    WriteString(sb, s);
                    return;
                case bool b:
                    sb.Append(b ? "true" : "false");
                    return;
                case int or long or short or byte or uint or ulong or ushort or sbyte:
                    sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                    return;
                case float f:
                    WriteDouble(sb, f);
                    return;
                case double d:
                    WriteDouble(sb, d);
                    return;
                case Enum e:
                    WriteString(sb, e.ToString());
                    return;
                case JsonObject obj:
                    WriteObject(sb, obj, pretty, depth);
                    return;
                case IDictionary<string, object> dict:
                    var copy = new JsonObject();
                    foreach (KeyValuePair<string, object> kv in dict)
                    {
                        copy[kv.Key] = kv.Value;
                    }
                    WriteObject(sb, copy, pretty, depth);
                    return;
                case IEnumerable list:
                    WriteArray(sb, list, pretty, depth);
                    return;
                default:
                    WriteString(sb, value.ToString());
                    return;
            }
        }

        private static void WriteDouble(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d))
            {
                sb.Append("null");
                return;
            }
            sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void WriteObject(StringBuilder sb, JsonObject obj, bool pretty, int depth)
        {
            if (obj.Count == 0)
            {
                sb.Append("{}");
                return;
            }
            sb.Append('{');
            bool first = true;
            foreach (KeyValuePair<string, object> kv in obj)
            {
                if (!first)
                {
                    sb.Append(',');
                }
                first = false;
                NewLine(sb, pretty, depth + 1);
                WriteString(sb, kv.Key);
                sb.Append(pretty ? ": " : ":");
                Write(sb, kv.Value, pretty, depth + 1);
            }
            NewLine(sb, pretty, depth);
            sb.Append('}');
        }

        private static void WriteArray(StringBuilder sb, IEnumerable list, bool pretty, int depth)
        {
            sb.Append('[');
            bool first = true;
            foreach (object item in list)
            {
                if (!first)
                {
                    sb.Append(',');
                }
                first = false;
                NewLine(sb, pretty, depth + 1);
                Write(sb, item, pretty, depth + 1);
            }
            if (!first)
            {
                NewLine(sb, pretty, depth);
            }
            sb.Append(']');
        }

        private static void NewLine(StringBuilder sb, bool pretty, int depth)
        {
            if (pretty)
            {
                sb.Append('\n');
                sb.Append(' ', depth * 2);
            }
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"':
                        sb.Append("\\\"");
                        break;
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\t':
                        sb.Append("\\t");
                        break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        private sealed class Parser
        {
            private readonly string _text;
            private int _pos;

            public Parser(string text)
            {
                _text = text ?? throw new ArgumentNullException(nameof(text));
            }

            public bool AtEnd
            {
                get
                {
                    return _pos >= _text.Length;
                }
            }

            public int Position
            {
                get
                {
                    return _pos;
                }
            }

            public void SkipWhitespace()
            {
                while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos]))
                {
                    _pos++;
                }
            }

            public object ReadValue()
            {
                if (AtEnd)
                {
                    throw new FormatException("Unexpected end of JSON");
                }
                char c = _text[_pos];
                switch (c)
                {
                    case '{':
                        return ReadObject();
                    case '[':
                        return ReadArray();
                    case '"':
                        return ReadString();
                    case 't':
                        Expect("true");
                        return true;
                    case 'f':
                        Expect("false");
                        return false;
                    case 'n':
                        Expect("null");
                        return null;
                    default:
                        return ReadNumber();
                }
            }

            private JsonObject ReadObject()
            {
                var obj = new JsonObject();
                _pos++;
                SkipWhitespace();
                if (Peek() == '}')
                {
                    _pos++;
                    return obj;
                }
                while (true)
                {
                    SkipWhitespace();
                    string key = ReadString();
                    SkipWhitespace();
                    Consume(':');
                    SkipWhitespace();
                    obj[key] = ReadValue();
                    SkipWhitespace();
                    char c = Next();
                    if (c == '}')
                    {
                        return obj;
                    }
                    if (c != ',')
                    {
                        throw new FormatException("Expected ',' or '}' at position " + (_pos - 1));
                    }
                }
            }

            private List<object> ReadArray()
            {
                var list = new List<object>();
                _pos++;
                SkipWhitespace();
                if (Peek() == ']')
                {
                    _pos++;
                    return list;
                }
                while (true)
                {
                    SkipWhitespace();
                    list.Add(ReadValue());
                    SkipWhitespace();
                    char c = Next();
                    if (c == ']')
                    {
                        return list;
                    }
                    if (c != ',')
                    {
                        throw new FormatException("Expected ',' or ']' at position " + (_pos - 1));
                    }
                }
            }

            private string ReadString()
            {
                Consume('"');
                var sb = new StringBuilder();
                while (true)
                {
                    char c = Next();
                    if (c == '"')
                    {
                        return sb.ToString();
                    }
                    if (c != '\\')
                    {
                        sb.Append(c);
                        continue;
                    }
                    char esc = Next();
                    switch (esc)
                    {
                        case '"':
                            sb.Append('"');
                            break;
                        case '\\':
                            sb.Append('\\');
                            break;
                        case '/':
                            sb.Append('/');
                            break;
                        case 'b':
                            sb.Append('\b');
                            break;
                        case 'f':
                            sb.Append('\f');
                            break;
                        case 'n':
                            sb.Append('\n');
                            break;
                        case 'r':
                            sb.Append('\r');
                            break;
                        case 't':
                            sb.Append('\t');
                            break;
                        case 'u':
                            if (_pos + 4 > _text.Length)
                            {
                                throw new FormatException("Truncated \\u escape");
                            }
                            sb.Append((char)int.Parse(_text.Substring(_pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            _pos += 4;
                            break;
                        default:
                            throw new FormatException("Invalid escape \\" + esc);
                    }
                }
            }

            private double ReadNumber()
            {
                int start = _pos;
                while (_pos < _text.Length && "+-0123456789.eE".IndexOf(_text[_pos]) >= 0)
                {
                    _pos++;
                }
                if (start == _pos)
                {
                    throw new FormatException("Unexpected character '" + _text[_pos] + "' at position " + _pos);
                }
                return double.Parse(_text.Substring(start, _pos - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }

            private void Expect(string literal)
            {
                if (string.CompareOrdinal(_text, _pos, literal, 0, literal.Length) != 0)
                {
                    throw new FormatException("Expected '" + literal + "' at position " + _pos);
                }
                _pos += literal.Length;
            }

            private char Peek()
            {
                return AtEnd ? '\0' : _text[_pos];
            }

            private char Next()
            {
                if (AtEnd)
                {
                    throw new FormatException("Unexpected end of JSON");
                }
                return _text[_pos++];
            }

            private void Consume(char expected)
            {
                char c = Next();
                if (c != expected)
                {
                    throw new FormatException("Expected '" + expected + "' at position " + (_pos - 1));
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text;

namespace RuinaMCP.Mcp
{
    /// <summary>A tool error the agent should see and can recover from (bad arguments, wrong phase, ...).</summary>
    public sealed class ToolException : Exception
    {
        public ToolException(string message) : base(message)
        {
        }
    }

    public sealed class ToolResult
    {
        public readonly List<JsonObject> Content = new List<JsonObject>();
        public bool IsError;

        /// <summary>The value a JSON result was made from, sent as structuredContent when the tool has an outputSchema.</summary>
        public object Structured;

        public static ToolResult Text(string text)
        {
            var r = new ToolResult();
            r.Content.Add(new JsonObject { { "type", "text" }, { "text", text } });
            return r;
        }

        public static ToolResult Json(object value)
        {
            ToolResult r = Text(Mcp.Json.Serialize(value, pretty: true));
            r.Structured = value;
            return r;
        }

        public static ToolResult Error(string message)
        {
            ToolResult r = Text(message);
            r.IsError = true;
            return r;
        }

        public ToolResult AddImage(byte[] data, string mimeType)
        {
            Content.Add(new JsonObject { { "type", "image" }, { "data", Convert.ToBase64String(data) }, { "mimeType", mimeType } });
            return this;
        }
    }

    /// <summary>
    /// MCP over the Streamable HTTP transport (spec 2025-03-26 / 2025-06-18). Every POST that carries a request gets
    /// one application/json reply; a GET opens a Server-Sent Events stream, used only for notifications about
    /// subscribed resources. Holds no Unity types, so it can be exercised outside the game.
    /// </summary>
    public sealed class McpServer
    {
        private static readonly string[] SupportedProtocolVersions = { "2025-06-18", "2025-03-26", "2024-11-05" };

        private readonly string _name;
        private readonly string _version;
        private readonly ApiSpec _api;
        private readonly Dictionary<string, Func<JsonObject, ToolResult>> _handlers = new Dictionary<string, Func<JsonObject, ToolResult>>(StringComparer.Ordinal);
        private readonly Action<string> _log;
        private readonly List<Resource> _resources = new List<Resource>();

        // Resource subscriptions by session id ("" for clients that send none).
        private readonly Dictionary<string, HashSet<string>> _subscribed = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly EventStreams _streams;

        public McpServer(string name, string version, ApiSpec api, Action<string> log)
        {
            _name = name;
            _version = version;
            _api = api;
            _log = log;
            _streams = new EventStreams(log);
        }

        /// <summary>Serves a resource: listed by resources/list, read with read (on an HTTP thread).</summary>
        public void AddResource(string uri, string name, string description, string mimeType, Func<string> read)
        {
            _resources.Add(new Resource { Uri = uri, Name = name, Description = description, MimeType = mimeType, Read = read });
        }

        /// <summary>Whether a notification about uri would reach anyone: a session subscribed to it has a stream open.</summary>
        public bool IsWatched(string uri)
        {
            return SubscribersOf(uri).Exists(_streams.IsOpen);
        }

        private List<string> SubscribersOf(string uri)
        {
            lock (_subscribed)
            {
                var sessions = new List<string>();
                foreach (KeyValuePair<string, HashSet<string>> kv in _subscribed)
                {
                    if (kv.Value.Contains(uri))
                    {
                        sessions.Add(kv.Key);
                    }
                }
                return sessions;
            }
        }

        /// <summary>Sends notifications/resources/updated for uri to the sessions subscribed to it. Never blocks.</summary>
        public void NotifyResourceUpdated(string uri, JsonObject meta)
        {
            List<string> sessions = SubscribersOf(uri);
            if (sessions.Count == 0)
            {
                return;
            }
            var parameters = new JsonObject { { "uri", uri } };
            if (meta != null)
            {
                parameters["_meta"] = meta;
            }
            _streams.Send(new JsonObject { { "jsonrpc", "2.0" }, { "method", "notifications/resources/updated" }, { "params", parameters } }, sessions);
        }

        /// <summary>
        /// Asked before every tool that isn't marked readOnlyHint in the API file runs (after its arguments are
        /// checked): the tool's name in, null to let it run or the refusal to send instead. The game sets it so that
        /// no tool does what the screen wouldn't take from a player at that moment (a tutorial or popup covering it).
        /// </summary>
        public Func<string, string> Gate { get; set; }

        /// <summary>
        /// Serves the API file's tool of this name with this handler. The handler gets arguments already checked
        /// against the tool's inputSchema, with defaults filled in.
        /// </summary>
        public void Bind(string toolName, Func<JsonObject, ToolResult> handler)
        {
            if (FindTool(toolName) == null)
            {
                _log("Tool '" + toolName + "' has a handler but no entry in the API file; it is not served.");
                return;
            }
            _handlers[toolName] = handler;
        }

        /// <summary>Logs API file tools that no code serves. They are left out of tools/list.</summary>
        public void ReportUnbound()
        {
            foreach (JsonObject tool in _api.Tools)
            {
                if (!_handlers.ContainsKey((string)tool["name"]))
                {
                    _log("Tool '" + tool["name"] + "' is in the API file but has no handler; it is not served.");
                }
            }
        }

        private JsonObject FindTool(string toolName)
        {
            return _api.Tools.Find(t => (string)t["name"] == toolName);
        }

        public HttpResponse HandleHttp(HttpRequest request)
        {
            // DNS-rebinding guard required by the transport spec: a browser page on another site must not reach us.
            string origin = request.Header("Origin");
            if (origin != null && !IsLocalOrigin(origin))
            {
                return HttpResponse.Text(403, "Forbidden", "Origin not allowed");
            }

            string path = request.Path;
            int query = path.IndexOf('?');
            if (query >= 0)
            {
                path = path.Substring(0, query);
            }
            if (path != "/mcp" && path != "/mcp/" && path != "/")
            {
                return HttpResponse.Text(404, "Not Found", "MCP endpoint is /mcp");
            }

            // Sessions exist only to scope subscriptions and event streams. A request with no session id, or with an
            // unknown one (from before the game restarted), is served all the same rather than refused with the
            // spec's 404: everything else here is stateless, and a client that doesn't re-initialize keeps working.
            string session = request.Header("Mcp-Session-Id") ?? "";
            if (request.Method == "GET")
            {
                // The server-initiated stream the transport allows: notifications about subscribed resources.
                string accept = request.Header("Accept") ?? "";
                if (accept.IndexOf("text/event-stream", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return HttpResponse.Text(406, "Not Acceptable", "GET opens an event stream: send Accept: text/event-stream");
                }
                return _streams.Open(session) ?? HttpResponse.Text(503, "Service Unavailable", "Too many event streams open");
            }
            if (request.Method == "DELETE")
            {
                // The client ends its session: its subscriptions and streams go.
                lock (_subscribed)
                {
                    _subscribed.Remove(session);
                }
                _streams.Close(session);
                return HttpResponse.Empty(200, "OK");
            }
            if (request.Method != "POST")
            {
                return HttpResponse.Empty(405, "Method Not Allowed");
            }

            object message;
            try
            {
                message = Json.Parse(Encoding.UTF8.GetString(request.Body));
            }
            catch (Exception e)
            {
                return HttpResponse.JsonBody(Json.Serialize(ErrorResponse(null, -32700, "Parse error: " + e.Message)));
            }

            object reply;
            string newSession = null;
            if (message is JsonObject single && (single["method"] as string) == "initialize" && single.ContainsKey("id"))
            {
                newSession = Guid.NewGuid().ToString("N");
                session = newSession;
            }
            if (message is List<object> batch)
            {
                var replies = new List<object>();
                foreach (object item in batch)
                {
                    JsonObject r = HandleMessage(item, session);
                    if (r != null)
                    {
                        replies.Add(r);
                    }
                }
                reply = replies.Count > 0 ? replies : null;
            }
            else
            {
                reply = HandleMessage(message, session);
            }

            if (reply == null)
            {
                // Only notifications or responses: the spec says 202 with no body.
                return HttpResponse.Empty(202, "Accepted");
            }
            HttpResponse response = HttpResponse.JsonBody(Json.Serialize(reply));
            if (newSession != null)
            {
                response.Headers["Mcp-Session-Id"] = newSession;
            }
            return response;
        }

        private static bool IsLocalOrigin(string origin)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri uri))
            {
                return false;
            }
            string host = uri.Host;
            return host == "localhost" || host == "127.0.0.1" || host == "[::1]" || host == "::1";
        }

        // Returns the JSON-RPC response, or null for notifications and client responses.
        public JsonObject HandleMessage(object message, string session = "")
        {
            if (!(message is JsonObject msg))
            {
                return ErrorResponse(null, -32600, "Invalid Request");
            }
            object id = msg["id"];
            string method = msg["method"] as string;
            bool isNotification = !msg.ContainsKey("id");
            if (method == null)
            {
                // A response to a server request (we never send any) or garbage: nothing to answer.
                return isNotification ? null : ErrorResponse(id, -32600, "Invalid Request");
            }
            JsonObject parameters = msg["params"] as JsonObject ?? new JsonObject();

            if (isNotification)
            {
                // notifications/initialized, notifications/cancelled, ...: nothing to do.
                return null;
            }

            try
            {
                switch (method)
                {
                    case "initialize":
                        return Result(id, Initialize(parameters));
                    case "ping":
                        return Result(id, new JsonObject());
                    case "tools/list":
                        return Result(id, ListTools());
                    case "tools/call":
                        return Result(id, CallTool(parameters));
                    case "resources/list":
                        return Result(id, ListResources());
                    case "resources/templates/list":
                        return Result(id, new JsonObject { { "resourceTemplates", new List<object>() } });
                    case "resources/read":
                        return Result(id, ReadResource(parameters));
                    case "resources/subscribe":
                    case "resources/unsubscribe":
                        return Result(id, Subscribe(parameters, session, method == "resources/subscribe"));
                    case "prompts/list":
                        return Result(id, new JsonObject { { "prompts", new List<object>() } });
                    default:
                        return ErrorResponse(id, -32601, "Method not found: " + method);
                }
            }
            catch (InvalidParamsException e)
            {
                return ErrorResponse(id, -32602, e.Message);
            }
            catch (ResourceNotFoundException e)
            {
                return ErrorResponse(id, -32002, e.Message);
            }
            catch (Exception e)
            {
                _log("Error handling " + method + ": " + e);
                return ErrorResponse(id, -32603, "Internal error: " + e.Message);
            }
        }

        private JsonObject Initialize(JsonObject parameters)
        {
            string requested = parameters["protocolVersion"] as string;
            string version = Array.IndexOf(SupportedProtocolVersions, requested) >= 0 ? requested : SupportedProtocolVersions[0];
            return new JsonObject
            {
                { "protocolVersion", version },
                {
                    "capabilities", new JsonObject
                    {
                        { "tools", new JsonObject { { "listChanged", false } } },
                        { "resources", new JsonObject { { "subscribe", true }, { "listChanged", false } } },
                    }
                },
                { "serverInfo", new JsonObject { { "name", _name }, { "version", _version } } },
                { "instructions", _api.Instructions },
            };
        }

        private JsonObject ListResources()
        {
            var list = new List<object>();
            foreach (Resource r in _resources)
            {
                list.Add(new JsonObject { { "uri", r.Uri }, { "name", r.Name }, { "description", r.Description }, { "mimeType", r.MimeType } });
            }
            return new JsonObject { { "resources", list } };
        }

        private Resource FindResource(JsonObject parameters)
        {
            if (!(parameters["uri"] is string uri))
            {
                throw new InvalidParamsException("params.uri must be a string");
            }
            Resource r = _resources.Find(x => x.Uri == uri);
            if (r == null)
            {
                // -32002 is the spec's code for an unknown resource.
                throw new ResourceNotFoundException("Resource not found: " + uri);
            }
            return r;
        }

        private JsonObject ReadResource(JsonObject parameters)
        {
            Resource r = FindResource(parameters);
            var content = new JsonObject { { "uri", r.Uri }, { "mimeType", r.MimeType }, { "text", r.Read() } };
            return new JsonObject { { "contents", new List<object> { content } } };
        }

        private JsonObject Subscribe(JsonObject parameters, string session, bool on)
        {
            Resource r = FindResource(parameters);
            lock (_subscribed)
            {
                if (!_subscribed.TryGetValue(session, out HashSet<string> uris))
                {
                    uris = new HashSet<string>(StringComparer.Ordinal);
                    _subscribed[session] = uris;
                }
                if (on)
                {
                    uris.Add(r.Uri);
                }
                else
                {
                    uris.Remove(r.Uri);
                }
            }
            return new JsonObject();
        }

        private JsonObject ListTools()
        {
            var tools = new List<object>();
            foreach (JsonObject spec in _api.Tools)
            {
                if (!_handlers.ContainsKey((string)spec["name"]))
                {
                    continue;
                }
                var tool = new JsonObject();
                foreach (string key in new[] { "name", "title", "description", "inputSchema", "outputSchema", "annotations" })
                {
                    if (spec[key] != null)
                    {
                        tool[key] = spec[key];
                    }
                }
                tools.Add(tool);
            }
            return new JsonObject { { "tools", tools } };
        }

        public bool IsReadOnly(string toolName)
        {
            return FindTool(toolName)["annotations"] is JsonObject annotations && annotations["readOnlyHint"] is bool readOnly && readOnly;
        }

        private JsonObject CallTool(JsonObject parameters)
        {
            string name = parameters["name"] as string;
            if (name == null || !_handlers.TryGetValue(name, out Func<JsonObject, ToolResult> handler))
            {
                throw new InvalidParamsException("Unknown tool: " + name);
            }
            JsonObject args = parameters["arguments"] as JsonObject ?? new JsonObject();

            ToolResult result;
            try
            {
                // Argument errors are tool errors, not protocol errors, so the agent sees them and can retry.
                JsonObject checkedArgs = SchemaValidator.Apply((JsonObject)FindTool(name)["inputSchema"], args);
                string refusal = Gate != null && !IsReadOnly(name) ? Gate(name) : null;
                result = refusal != null ? ToolResult.Error(refusal) : handler(checkedArgs);
            }
            catch (ToolException e)
            {
                result = ToolResult.Error(e.Message);
            }
            catch (TimeoutException e)
            {
                result = ToolResult.Error("Timed out: " + e.Message);
            }
            catch (Exception e)
            {
                _log("Tool " + name + " threw: " + e);
                result = ToolResult.Error("Tool failed: " + e.GetType().Name + ": " + e.Message);
            }
            var reply = new JsonObject { { "content", result.Content }, { "isError", result.IsError } };
            if (!result.IsError && FindTool(name)["outputSchema"] is JsonObject outputSchema && result.Structured != null)
            {
                // Serialized and parsed back, so the value is plain JSON (the handlers build it from CLR types).
                object structured = Json.Parse(Json.Serialize(result.Structured));
                if (structured is JsonObject)
                {
                    ReportMismatches(name, OutputSchema.Check(outputSchema, structured));
                    reply["structuredContent"] = structured;
                }
            }
            return reply;
        }

        private readonly HashSet<string> _reportedMismatches = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Logs, once each, the places where a result disagrees with its tool's outputSchema: a schema bug.</summary>
        private void ReportMismatches(string tool, List<string> problems)
        {
            foreach (string problem in problems)
            {
                // Array indexes are dropped from the key, so one problem repeated down a list is logged once.
                string key = tool + " " + System.Text.RegularExpressions.Regex.Replace(problem, @"\[\d+\]", "[]");
                lock (_reportedMismatches)
                {
                    if (!_reportedMismatches.Add(key))
                    {
                        continue;
                    }
                }
                _log("Result of '" + tool + "' doesn't match its outputSchema: " + problem);
            }
        }

        private static JsonObject Result(object id, object result)
        {
            return new JsonObject { { "jsonrpc", "2.0" }, { "id", id }, { "result", result } };
        }

        private static JsonObject ErrorResponse(object id, int code, string message)
        {
            return new JsonObject
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "error", new JsonObject { { "code", code }, { "message", message } } },
            };
        }

        private sealed class Resource
        {
            public string Uri;
            public string Name;
            public string Description;
            public string MimeType;
            public Func<string> Read;
        }

        private sealed class ResourceNotFoundException : Exception
        {
            public ResourceNotFoundException(string message) : base(message)
            {
            }
        }

        private sealed class InvalidParamsException : Exception
        {
            public InvalidParamsException(string message) : base(message)
            {
            }
        }
    }

    /// <summary>
    /// Typed reads of tool arguments. Arguments reach handlers already checked against the API file's inputSchema
    /// with defaults filled in, so these only convert; the throws are a backstop for a handler that disagrees
    /// with its schema.
    /// </summary>
    public static class Args
    {
        public static int Int(JsonObject args, string name)
        {
            if (args[name] is double d && d == Math.Floor(d))
            {
                return (int)d;
            }
            throw new ToolException("Argument '" + name + "' must be an integer");
        }

        public static int? OptionalInt(JsonObject args, string name)
        {
            return args[name] == null ? (int?)null : Int(args, name);
        }

        public static double Number(JsonObject args, string name)
        {
            if (args[name] is double d)
            {
                return d;
            }
            throw new ToolException("Argument '" + name + "' must be a number");
        }

        public static string Str(JsonObject args, string name)
        {
            if (args[name] is string s)
            {
                return s;
            }
            throw new ToolException("Argument '" + name + "' must be a string");
        }

        public static string OptionalStr(JsonObject args, string name)
        {
            return args[name] == null ? null : Str(args, name);
        }

        public static bool Bool(JsonObject args, string name)
        {
            if (args[name] is bool b)
            {
                return b;
            }
            throw new ToolException("Argument '" + name + "' must be true or false");
        }

        public static List<object> List(JsonObject args, string name)
        {
            if (args[name] is List<object> list)
            {
                return list;
            }
            throw new ToolException("Argument '" + name + "' must be an array");
        }
    }
}

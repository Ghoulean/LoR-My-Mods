using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace RuinaMCP.Mcp
{
    /// <summary>
    /// The Server-Sent Events streams clients open with GET (Streamable HTTP transport), over which the server sends
    /// notifications. Each stream belongs to the session named by its Mcp-Session-Id ("" for a client without one).
    /// A message for a session goes to one of its streams, the newest, as the transport requires.
    /// </summary>
    public sealed class EventStreams
    {
        // Clients reconnect a dropped stream, so a few abandoned ones can pile up before their writes fail.
        private const int MaxStreams = 8;
        private const int KeepAliveMs = 15000;
        private const int MaxQueued = 64;

        private readonly object _lock = new object();
        private readonly List<Client> _clients = new List<Client>();
        private readonly Action<string> _log;

        public EventStreams(Action<string> log)
        {
            _log = log;
        }

        /// <summary>Whether the session has a stream open.</summary>
        public bool IsOpen(string session)
        {
            lock (_lock)
            {
                return _clients.Exists(c => c.Session == session);
            }
        }

        /// <summary>The response to a GET that asks for an event stream; null when there are too many open.</summary>
        public HttpResponse Open(string session)
        {
            var client = new Client { Session = session };
            lock (_lock)
            {
                if (_clients.Count >= MaxStreams)
                {
                    return null;
                }
                _clients.Add(client);
            }
            var response = new HttpResponse { Streamed = stream => Pump(client, stream) };
            response.Headers["Content-Type"] = "text/event-stream";
            response.Headers["Cache-Control"] = "no-cache";
            return response;
        }

        /// <summary>
        /// Queues a JSON-RPC message for each of these sessions that has a stream open. Never blocks: callable from
        /// the game's main thread.
        /// </summary>
        public void Send(JsonObject message, ICollection<string> sessions)
        {
            string text = Json.Serialize(message);
            lock (_lock)
            {
                foreach (string session in sessions)
                {
                    Client client = _clients.FindLast(c => c.Session == session);
                    if (client == null)
                    {
                        continue;
                    }
                    lock (client.Queue)
                    {
                        // A client that stopped reading drops old messages rather than holding memory without bound.
                        if (client.Queue.Count >= MaxQueued)
                        {
                            client.Queue.Dequeue();
                        }
                        client.Queue.Enqueue(text);
                    }
                    client.Signal.Set();
                }
            }
        }

        private void Pump(Client client, Stream stream)
        {
            try
            {
                // A comment first, so the client sees the stream open at once.
                Write(stream, ": ruina-mcp event stream\n\n");
                while (true)
                {
                    client.Signal.WaitOne(KeepAliveMs);
                    if (client.Closed)
                    {
                        return;
                    }
                    var batch = new List<string>();
                    lock (client.Queue)
                    {
                        while (client.Queue.Count > 0)
                        {
                            batch.Add(client.Queue.Dequeue());
                        }
                    }
                    if (batch.Count == 0)
                    {
                        // Writing is the only way to notice a client that has gone.
                        Write(stream, ": keep-alive\n\n");
                        continue;
                    }
                    foreach (string message in batch)
                    {
                        Write(stream, "event: message\ndata: " + message + "\n\n");
                    }
                }
            }
            catch (IOException)
            {
                // The client closed the stream.
            }
            catch (ObjectDisposedException)
            {
                // The connection was torn down.
            }
            catch (Exception e)
            {
                _log("Event stream failed: " + e.Message);
            }
            finally
            {
                lock (_lock)
                {
                    _clients.Remove(client);
                }
            }
        }

        private static void Write(Stream stream, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }

        /// <summary>Closes the session's streams (the session ended).</summary>
        public void Close(string session)
        {
            lock (_lock)
            {
                foreach (Client client in _clients)
                {
                    if (client.Session == session)
                    {
                        client.Closed = true;
                        client.Signal.Set();
                    }
                }
            }
        }

        private sealed class Client
        {
            public string Session;
            public volatile bool Closed;
            public readonly Queue<string> Queue = new Queue<string>();
            public readonly AutoResetEvent Signal = new AutoResetEvent(false);
        }
    }
}

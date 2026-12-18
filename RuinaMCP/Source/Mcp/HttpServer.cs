using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace RuinaMCP.Mcp
{
    public sealed class HttpRequest
    {
        public string Method;
        public string Path;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public byte[] Body = new byte[0];

        public string Header(string name)
        {
            return Headers.TryGetValue(name, out string v) ? v : null;
        }
    }

    public sealed class HttpResponse
    {
        public int Status = 200;
        public string Reason = "OK";
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public byte[] Body = new byte[0];

        /// <summary>
        /// For a streamed body (Server-Sent Events): called with the connection's stream after the headers, instead
        /// of sending Body. It writes until it returns; the connection is then closed, which ends the body.
        /// </summary>
        public Action<Stream> Streamed;

        public static HttpResponse Text(int status, string reason, string body)
        {
            var r = new HttpResponse { Status = status, Reason = reason, Body = Encoding.UTF8.GetBytes(body ?? "") };
            r.Headers["Content-Type"] = "text/plain; charset=utf-8";
            return r;
        }

        public static HttpResponse JsonBody(string json)
        {
            var r = new HttpResponse { Body = Encoding.UTF8.GetBytes(json) };
            r.Headers["Content-Type"] = "application/json; charset=utf-8";
            return r;
        }

        public static HttpResponse Empty(int status, string reason)
        {
            return new HttpResponse { Status = status, Reason = reason };
        }
    }

    /// <summary>
    /// Minimal HTTP/1.1 server on a raw TcpListener, bound to loopback only. Not HttpListener: Mono's HttpListener
    /// varies between Unity builds, and MCP needs nothing beyond request/response with Content-Length bodies, and
    /// one streamed body (the Server-Sent Events stream of a GET), which ends when the connection closes.
    /// Each connection gets a background thread; handlers run on that thread, never on Unity's main thread.
    /// </summary>
    public sealed class HttpServer
    {
        private const int MaxHeaderBytes = 64 * 1024;
        private const int MaxBodyBytes = 8 * 1024 * 1024;
        private const int IdleTimeoutMs = 5 * 60 * 1000;

        private readonly int _port;
        private readonly Func<HttpRequest, HttpResponse> _handler;
        private readonly Action<string> _log;
        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;

        public HttpServer(int port, Func<HttpRequest, HttpResponse> handler, Action<string> log)
        {
            _port = port;
            _handler = handler;
            _log = log;
        }

        public void Start()
        {
            _listener = new TcpListener(IPAddress.Loopback, _port);
            _listener.Start();
            _running = true;
            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "RuinaMCP accept" };
            _acceptThread.Start();
        }

        public void Stop()
        {
            _running = false;
            try
            {
                _listener?.Stop();
            }
            catch (Exception)
            {
                // Shutting down anyway.
            }
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client;
                try
                {
                    client = _listener.AcceptTcpClient();
                }
                catch (Exception e)
                {
                    if (_running)
                    {
                        _log("Accept failed: " + e.Message);
                    }
                    continue;
                }
                var t = new Thread(() => Serve(client)) { IsBackground = true, Name = "RuinaMCP connection" };
                t.Start();
            }
        }

        private void Serve(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.NoDelay = true;
                    client.ReceiveTimeout = IdleTimeoutMs;
                    NetworkStream net = client.GetStream();
                    var input = new BufferedStream(net);
                    while (_running)
                    {
                        HttpRequest request = ReadRequest(input, out bool keepAlive);
                        if (request == null)
                        {
                            return;
                        }
                        HttpResponse response;
                        try
                        {
                            response = _handler(request);
                        }
                        catch (Exception e)
                        {
                            _log("Handler threw: " + e);
                            response = HttpResponse.Text(500, "Internal Server Error", e.Message);
                        }
                        if (response.Streamed != null)
                        {
                            WriteStreamedResponse(net, response);
                            return;
                        }
                        WriteResponse(net, response, keepAlive);
                        if (!keepAlive)
                        {
                            return;
                        }
                    }
                }
                catch (IOException)
                {
                    // Client went away or idled out.
                }
                catch (BadRequestException e)
                {
                    TryWrite(client, HttpResponse.Text(400, "Bad Request", e.Message));
                }
                catch (Exception e)
                {
                    _log("Connection error: " + e);
                }
            }
        }

        private static void TryWrite(TcpClient client, HttpResponse response)
        {
            try
            {
                WriteResponse(client.GetStream(), response, false);
            }
            catch (Exception)
            {
                // Best effort.
            }
        }

        private static HttpRequest ReadRequest(Stream input, out bool keepAlive)
        {
            keepAlive = false;
            string requestLine = ReadLine(input, allowEof: true);
            if (requestLine == null)
            {
                return null;
            }
            string[] parts = requestLine.Split(' ');
            if (parts.Length < 3)
            {
                throw new BadRequestException("Malformed request line");
            }
            var request = new HttpRequest { Method = parts[0].ToUpperInvariant(), Path = parts[1] };
            int headerBytes = requestLine.Length;
            while (true)
            {
                string line = ReadLine(input, allowEof: false);
                if (line.Length == 0)
                {
                    break;
                }
                headerBytes += line.Length;
                if (headerBytes > MaxHeaderBytes)
                {
                    throw new BadRequestException("Headers too large");
                }
                int colon = line.IndexOf(':');
                if (colon > 0)
                {
                    request.Headers[line.Substring(0, colon).Trim()] = line.Substring(colon + 1).Trim();
                }
            }

            string connection = request.Header("Connection") ?? "";
            bool http10 = parts[2].EndsWith("1.0", StringComparison.Ordinal);
            keepAlive = http10
                ? connection.IndexOf("keep-alive", StringComparison.OrdinalIgnoreCase) >= 0
                : connection.IndexOf("close", StringComparison.OrdinalIgnoreCase) < 0;

            string transferEncoding = request.Header("Transfer-Encoding");
            if (transferEncoding != null && transferEncoding.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                request.Body = ReadChunked(input);
            }
            else if (request.Header("Content-Length") is string lengthText)
            {
                if (!int.TryParse(lengthText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int length) || length < 0 || length > MaxBodyBytes)
                {
                    throw new BadRequestException("Bad Content-Length");
                }
                request.Body = ReadExactly(input, length);
            }
            return request;
        }

        private static byte[] ReadChunked(Stream input)
        {
            var body = new MemoryStream();
            while (true)
            {
                string sizeLine = ReadLine(input, allowEof: false);
                int semi = sizeLine.IndexOf(';');
                if (semi >= 0)
                {
                    sizeLine = sizeLine.Substring(0, semi);
                }
                if (!int.TryParse(sizeLine.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int size) || size < 0)
                {
                    throw new BadRequestException("Bad chunk size");
                }
                if (size == 0)
                {
                    // Trailers, then the blank line.
                    while (ReadLine(input, allowEof: false).Length > 0)
                    {
                    }
                    return body.ToArray();
                }
                if (body.Length + size > MaxBodyBytes)
                {
                    throw new BadRequestException("Body too large");
                }
                byte[] chunk = ReadExactly(input, size);
                body.Write(chunk, 0, chunk.Length);
                ReadLine(input, allowEof: false);
            }
        }

        private static byte[] ReadExactly(Stream input, int length)
        {
            var buffer = new byte[length];
            int read = 0;
            while (read < length)
            {
                int n = input.Read(buffer, read, length - read);
                if (n <= 0)
                {
                    throw new IOException("Connection closed mid-body");
                }
                read += n;
            }
            return buffer;
        }

        // Reads one CRLF- (or LF-) terminated line as Latin-1. Returns null on a clean EOF before any byte, if allowed.
        private static string ReadLine(Stream input, bool allowEof)
        {
            var sb = new StringBuilder();
            while (true)
            {
                int b = input.ReadByte();
                if (b < 0)
                {
                    if (allowEof && sb.Length == 0)
                    {
                        return null;
                    }
                    throw new IOException("Connection closed mid-line");
                }
                if (b == '\n')
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] == '\r')
                    {
                        sb.Length--;
                    }
                    return sb.ToString();
                }
                if (sb.Length > MaxHeaderBytes)
                {
                    throw new BadRequestException("Line too long");
                }
                sb.Append((char)b);
            }
        }

        private static void WriteResponse(Stream output, HttpResponse response, bool keepAlive)
        {
            var head = new StringBuilder();
            head.Append("HTTP/1.1 ").Append(response.Status.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(response.Reason).Append("\r\n");
            foreach (KeyValuePair<string, string> h in response.Headers)
            {
                head.Append(h.Key).Append(": ").Append(h.Value).Append("\r\n");
            }
            head.Append("Content-Length: ").Append(response.Body.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            head.Append("Connection: ").Append(keepAlive ? "keep-alive" : "close").Append("\r\n\r\n");
            byte[] headBytes = Encoding.ASCII.GetBytes(head.ToString());
            output.Write(headBytes, 0, headBytes.Length);
            output.Write(response.Body, 0, response.Body.Length);
            output.Flush();
        }

        private static void WriteStreamedResponse(Stream output, HttpResponse response)
        {
            // No Content-Length and no chunking: the body runs until the connection closes (RFC 9112, 6.3).
            var head = new StringBuilder();
            head.Append("HTTP/1.1 ").Append(response.Status.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(response.Reason).Append("\r\n");
            foreach (KeyValuePair<string, string> h in response.Headers)
            {
                head.Append(h.Key).Append(": ").Append(h.Value).Append("\r\n");
            }
            head.Append("Connection: close\r\n\r\n");
            byte[] headBytes = Encoding.ASCII.GetBytes(head.ToString());
            output.Write(headBytes, 0, headBytes.Length);
            output.Flush();
            response.Streamed(output);
        }

        private sealed class BadRequestException : Exception
        {
            public BadRequestException(string message) : base(message)
            {
            }
        }
    }
}

using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace HumankindLLMBridge
{
    internal sealed partial class BridgeHttpServer
    {
        private static async Task<int> ReadWithTimeoutAsync(
            TcpClient client, NetworkStream stream, byte[] buffer, int offset, int count, int timeoutMs)
        {
            Task<int> readTask = stream.ReadAsync(buffer, offset, count);
            using (var delayCts = new CancellationTokenSource())
            {
                Task delayTask = Task.Delay(Math.Max(1, timeoutMs), delayCts.Token);
                Task completed = await Task.WhenAny(readTask, delayTask).ConfigureAwait(false);
                if (completed == readTask)
                {
                    delayCts.Cancel();
                    return await readTask.ConfigureAwait(false);
                }
            }
            ObserveFaultOnTimeout(readTask);
            TryCloseClient(client);
            throw new TimeoutException("HTTP client read timed out.");
        }

        private static async Task RunWithTimeoutAsync(TcpClient client, Task ioTask, int timeoutMs, string opName)
        {
            using (var delayCts = new CancellationTokenSource())
            {
                Task delayTask = Task.Delay(Math.Max(1, timeoutMs), delayCts.Token);
                Task completed = await Task.WhenAny(ioTask, delayTask).ConfigureAwait(false);
                if (completed == ioTask)
                {
                    delayCts.Cancel();
                    await ioTask.ConfigureAwait(false);
                    return;
                }
            }
            ObserveFaultOnTimeout(ioTask);
            TryCloseClient(client);
            throw new TimeoutException("HTTP client " + opName + " timed out.");
        }

        private static Task WriteWithTimeoutAsync(
            TcpClient client, NetworkStream stream, byte[] buffer, int offset, int count, int timeoutMs) =>
            RunWithTimeoutAsync(client, stream.WriteAsync(buffer, offset, count), timeoutMs, "write");

        private static async Task TryWriteJsonResponseAsync(
            TcpClient client, NetworkStream stream, int code, string statusText, object payload, bool useGzip, int timeoutMs = WriteTimeoutMs)
        {
            try
            {
                await WriteJsonResponseAsync(client, stream, code, statusText, payload, useGzip, timeoutMs).ConfigureAwait(false);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Socket already closed or timed out while writing error response.
            }
        }

        private static async Task<HttpRequestData> ReadHttpRequestAsync(TcpClient client, NetworkStream stream)
        {
            using (var headerBytes = new MemoryStream(4096))
            {
                var buf = new byte[4096];
                int headerEnd = -1;
                int totalRead = 0;
                Stopwatch headerClock = Stopwatch.StartNew();

                while (totalRead <= MaxHeaderBytes)
                {
                    int remaining = ReadTimeoutMs - (int)headerClock.ElapsedMilliseconds;
                    if (remaining <= 0)
                    {
                        TryCloseClient(client);
                        throw new TimeoutException("HTTP header read timed out.");
                    }
                    int toRead = Math.Min(buf.Length, (MaxHeaderBytes + 1) - totalRead);
                    int n = await ReadWithTimeoutAsync(client, stream, buf, 0, toRead, remaining).ConfigureAwait(false);
                    if (n <= 0) break;

                    int prevLen = totalRead;
                    headerBytes.Write(buf, 0, n);
                    totalRead += n;

                    byte[] rawBuf = headerBytes.GetBuffer();
                    int searchStart = Math.Max(0, prevLen - 3);
                    headerEnd = FindHeaderTerminator(rawBuf, totalRead, searchStart);
                    if (headerEnd >= 0) break;
                }

                if (headerEnd < 0)
                {
                    if (totalRead >= MaxHeaderBytes)
                        throw new HttpProtocolError(431, "Request Header Fields Too Large", "Request headers exceed maximum size.");
                    return null;
                }
                if (headerEnd > MaxHeaderBytes)
                    throw new HttpProtocolError(431, "Request Header Fields Too Large", "Request headers exceed maximum size.");

                byte[] allBytes = headerBytes.GetBuffer();
                var headerText = Encoding.ASCII.GetString(allBytes, 0, headerEnd);
                var lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
                if (lines.Length == 0) return null;

                var firstParts = lines[0].Split(' ');
                if (firstParts.Length < 2) return null;

                var data = new HttpRequestData
                {
                    Method = firstParts[0].ToUpperInvariant()
                };

                var rawUrl = firstParts[1];
                int qIdx = rawUrl.IndexOf('?');
                if (qIdx >= 0)
                {
                    data.Path = rawUrl.Substring(0, qIdx);
                    var qStr = rawUrl.Substring(qIdx + 1);
                    foreach (var pair in qStr.Split('&'))
                    {
                        if (string.IsNullOrEmpty(pair)) continue;
                        int eq = pair.IndexOf('=');
                        if (eq <= 0) throw new PlayerInputError("Query values must be explicit.");
                        string key = Uri.UnescapeDataString(pair.Substring(0, eq));
                        if (data.Query.ContainsKey(key)) throw new PlayerInputError("Duplicate query field.");
                        data.Query[key] = Uri.UnescapeDataString(pair.Substring(eq + 1));
                    }
                }
                else
                {
                    data.Path = rawUrl;
                }

                int contentLength = 0;
                bool hasContentLength = false;
                for (int i = 1; i < lines.Length; i++)
                {
                    int colon = lines[i].IndexOf(':');
                    if (colon <= 0) continue;
                    var k = lines[i].Substring(0, colon).Trim().ToLowerInvariant();
                    var v = lines[i].Substring(colon + 1).Trim();
                    if (k == "transfer-encoding")
                    {
                        if (v.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
                            throw new HttpProtocolError(411, "Length Required", "Chunked transfer encoding is not supported; supply Content-Length.");
                        throw new HttpProtocolError(400, "Bad Request", "Unsupported Transfer-Encoding.");
                    }
                    if (k == "content-length")
                    {
                        if (hasContentLength)
                            throw new HttpProtocolError(400, "Bad Request", "Duplicate Content-Length header.");
                        hasContentLength = true;
                        if (!int.TryParse(v, out contentLength) || contentLength < 0 || contentLength > MaxBodyBytes)
                            throw new PlayerInputError("Unsupported body length.");
                    }
                    data.Headers[k] = v;
                }

                if (contentLength > 0 && contentLength <= MaxBodyBytes)
                {
                    int bodyStart = headerEnd + 4;
                    int already = totalRead - bodyStart;
                    var bodyBuf = new byte[contentLength];
                    if (already > 0)
                    {
                        int copy = Math.Min(already, contentLength);
                        Buffer.BlockCopy(allBytes, bodyStart, bodyBuf, 0, copy);
                    }

                    int offset = Math.Min(Math.Max(0, already), contentLength);
                    Stopwatch bodyClock = Stopwatch.StartNew();
                    while (offset < contentLength)
                    {
                        int remaining = ReadTimeoutMs - (int)bodyClock.ElapsedMilliseconds;
                        if (remaining <= 0)
                        {
                            TryCloseClient(client);
                            throw new TimeoutException("HTTP body read timed out.");
                        }
                        int n = await ReadWithTimeoutAsync(client, stream, bodyBuf, offset, contentLength - offset, remaining).ConfigureAwait(false);
                        if (n <= 0) break;
                        offset += n;
                    }
                    if (offset != contentLength) throw new PlayerInputError("Incomplete request body.");
                    data.Body = Encoding.UTF8.GetString(bodyBuf, 0, offset);
                }

                return data;
            }
        }

        private static int FindHeaderTerminator(byte[] data, int length, int startIndex)
        {
            int limit = length - 4;
            for (int i = Math.Max(0, startIndex); i <= limit; i++)
            {
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10)
                    return i;
            }
            return -1;
        }
    }
}

using System;
using System.IO;
using System.IO.Compression;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace HumankindLLMBridge
{
    internal sealed partial class BridgeHttpServer
    {
        private const int GzipThresholdBytes = 512;
        private const int JsonStreamWriterBufferBytes = 4096;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        // Streams UTF-8 JSON directly into MemoryStream or GZipStream without allocating intermediate
        // multi-megabyte UTF-16 string or rawBytes LOH buffers, preserving byte-identical JSON schema
        // and the >512-byte Content-Encoding: gzip threshold.
        private static async Task WriteJsonResponseAsync(
            TcpClient client, NetworkStream stream, int code, string statusText, object payload, bool useGzip, int timeoutMs = WriteTimeoutMs)
        {
            using (var bodyStream = new MemoryStream(JsonStreamWriterBufferBytes))
            {
                bool compressed = SerializeJsonPayload(bodyStream, payload, useGzip);
                int bodyLength = (int)bodyStream.Length;

                var sb = new StringBuilder(256);
                sb.Append("HTTP/1.1 ").Append(code).Append(' ').Append(statusText).Append("\r\n");
                sb.Append("Content-Type: application/json; charset=utf-8\r\n");
                if (compressed)
                    sb.Append("Content-Encoding: gzip\r\n");
                sb.Append("Content-Length: ").Append(bodyLength).Append("\r\n");
                sb.Append("Connection: close\r\n");
                sb.Append("\r\n");

                byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
                await WriteWithTimeoutAsync(client, stream, headerBytes, 0, headerBytes.Length, timeoutMs).ConfigureAwait(false);
                if (bodyLength > 0)
                    await WriteWithTimeoutAsync(client, stream, bodyStream.GetBuffer(), 0, bodyLength, timeoutMs).ConfigureAwait(false);
                await RunWithTimeoutAsync(client, stream.FlushAsync(), timeoutMs, "flush").ConfigureAwait(false);
            }
        }

        private static bool SerializeJsonPayload(MemoryStream output, object payload, bool allowGzip)
        {
            var serializer = JsonSerializer.Create(JsonSettings);
            if (!allowGzip)
            {
                WriteJsonToStream(serializer, output, payload);
                return false;
            }

            using (var sink = new ThresholdGzipStream(output, GzipThresholdBytes))
            {
                WriteJsonToStream(serializer, sink, payload);
                return sink.Complete();
            }
        }

        private static void WriteJsonToStream(JsonSerializer serializer, Stream target, object payload)
        {
            using (var sw = new StreamWriter(target, Utf8NoBom, JsonStreamWriterBufferBytes, leaveOpen: true))
            using (var jw = new JsonTextWriter(sw) { CloseOutput = false, Formatting = serializer.Formatting })
            {
                serializer.Serialize(jw, payload);
                jw.Flush();
            }
        }

        // Buffers up to thresholdBytes on the stack-sized prefix buffer; once payload exceeds
        // thresholdBytes, switches seamlessly to streaming GZipStream directly into output.
        private sealed class ThresholdGzipStream : Stream
        {
            private readonly Stream _output;
            private readonly byte[] _prefix;
            private int _bufferedCount;
            private GZipStream _gzip;
            private bool _usedGzip;
            private bool _completed;

            public ThresholdGzipStream(Stream output, int thresholdBytes)
            {
                _output = output;
                _prefix = new byte[thresholdBytes];
            }

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                if (count <= 0) return;
                if (_gzip != null)
                {
                    _gzip.Write(buffer, offset, count);
                    return;
                }

                if (_bufferedCount + count <= _prefix.Length)
                {
                    Buffer.BlockCopy(buffer, offset, _prefix, _bufferedCount, count);
                    _bufferedCount += count;
                    return;
                }

                _gzip = new GZipStream(_output, CompressionLevel.Fastest, true);
                _usedGzip = true;
                if (_bufferedCount > 0)
                {
                    _gzip.Write(_prefix, 0, _bufferedCount);
                    _bufferedCount = 0;
                }
                _gzip.Write(buffer, offset, count);
            }

            public bool Complete()
            {
                if (_completed) return _usedGzip;
                _completed = true;
                if (_gzip != null)
                {
                    _gzip.Dispose();
                    _gzip = null;
                    return true;
                }
                if (_bufferedCount > 0)
                {
                    _output.Write(_prefix, 0, _bufferedCount);
                    _bufferedCount = 0;
                }
                return false;
            }

            public override void Flush()
            {
                if (_gzip != null) _gzip.Flush();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && _gzip != null)
                {
                    _gzip.Dispose();
                    _gzip = null;
                }
                base.Dispose(disposing);
            }

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
        }
    }
}

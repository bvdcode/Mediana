// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspWireReader(Stream source, MediaBufferAllocator allocator) : IDisposable
    {
        private static ReadOnlySpan<byte> HeaderEnd => "\r\n\r\n"u8;
        private WritableMediaBuffer storage = allocator.Allocate(4096);
        private int start;
        private int end;

        /// <summary>The returned bytes are borrowed until the next read or disposal.</summary>
        public async ValueTask<RtspRecord?> ReadAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await EnsureAsync(1, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            if (storage.Span[start] == (byte)'$')
            {
                await RequireAsync(4, cancellationToken).ConfigureAwait(false);
                byte channel = storage.Span[start + 1];
                int length = BinaryPrimitives.ReadUInt16BigEndian(storage.Span[(start + 2)..]);
                await RequireAsync(4 + length, cancellationToken).ConfigureAwait(false);
                Memory<byte> payload = storage.Memory.Slice(start + 4, length);
                start += 4 + length;
                return new RtspRecord(channel, payload);
            }

            return new RtspRecord(await ReadResponseAsync(false, cancellationToken).ConfigureAwait(false));
        }

        public async ValueTask<RtspMessage> ReadResponseAsync(bool http, CancellationToken cancellationToken)
        {
            int searchStart = 0;
            int headerLength;
            while (true)
            {
                int match = storage.Span[(start + searchStart)..end].IndexOf(HeaderEnd);
                if (match >= 0)
                {
                    headerLength = searchStart + match;
                    break;
                }
                int available = end - start;
                searchStart = Math.Max(0, available - HeaderEnd.Length + 1);
                await RequireAsync(checked(available + 1), cancellationToken).ConfigureAwait(false);
            }

            string header = Encoding.UTF8.GetString(storage.Span.Slice(start, headerLength));
            (int status, Dictionary<string, string> headers) = ParseHeader(header, http);
            int bodyStart = headerLength + HeaderEnd.Length;
            int bodyLength = http ? 0 : ParseBodyLength(headers);
            await RequireAsync(checked(bodyStart + bodyLength), cancellationToken).ConfigureAwait(false);
            ReadOnlyMemory<byte> body = storage.Memory.Slice(start + bodyStart, bodyLength);
            start += bodyStart + bodyLength;
            return new(status, headers, body);
        }

        private static (int Status, Dictionary<string, string> Headers) ParseHeader(string header, bool http)
        {
            string[] lines = header.Split("\r\n");
            ReadOnlySpan<char> statusLine = lines[0];
            bool supported = http
                ? statusLine.StartsWith("HTTP/1.0 ", StringComparison.Ordinal) || statusLine.StartsWith("HTTP/1.1 ", StringComparison.Ordinal)
                : statusLine.StartsWith("RTSP/1.0 ", StringComparison.Ordinal);
            if (!supported || statusLine.Length < 12 ||
                !int.TryParse(statusLine.Slice(9, 3), NumberStyles.None, CultureInfo.InvariantCulture, out int status) ||
                (statusLine.Length > 12 && statusLine[12] != ' '))
            {
                throw new InvalidDataException(http ? "Expected an HTTP tunnel response." : "Expected an RTSP/1.0 response.");
            }

            Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0)
                {
                    throw new InvalidDataException("Invalid RTSP response header.");
                }
                string name = lines[i][..colon];
                string value = lines[i][(colon + 1)..].Trim();
                if (name.Any(static ch => !char.IsAsciiLetterOrDigit(ch) && ch is not '-' and not '_'))
                {
                    throw new InvalidDataException("Invalid RTSP response header name.");
                }
                if (!headers.TryAdd(name, value))
                {
                    if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("CSeq", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException("Conflicting RTSP response framing headers.");
                    }
                    headers[name] = headers[name] + ", " + value;
                }
            }
            return (status, headers);
        }

        private static int ParseBodyLength(Dictionary<string, string> headers)
        {
            if (!headers.TryGetValue("Content-Length", out string? value))
            {
                return 0;
            }
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int length))
            {
                throw new InvalidDataException("Invalid RTSP response Content-Length.");
            }
            return length;
        }

        private async ValueTask RequireAsync(int count, CancellationToken cancellationToken)
        {
            if (!await EnsureAsync(count, cancellationToken).ConfigureAwait(false))
            {
                throw new EndOfStreamException("The RTSP connection closed inside a message.");
            }
        }

        private async ValueTask<bool> EnsureAsync(int count, CancellationToken cancellationToken)
        {
            while (end - start < count)
            {
                if (start != 0)
                {
                    storage.Span[start..end].CopyTo(storage.Span);
                    end -= start;
                    start = 0;
                }
                if (end == storage.Memory.Length)
                {
                    int target = checked((int)Math.Min(Array.MaxLength, Math.Max(count, (long)end * 2)));
                    if (target <= end)
                    {
                        throw new InvalidDataException("The RTSP message exceeds the contiguous buffer size.");
                    }
                    WritableMediaBuffer expanded = allocator.Allocate(target);
                    storage.Span[..end].CopyTo(expanded.Span);
                    storage.Dispose();
                    storage = expanded;
                }
                int countRead = await source.ReadAsync(storage.Memory[end..], cancellationToken).ConfigureAwait(false);
                if (countRead == 0)
                {
                    return false;
                }
                end += countRead;
            }
            return true;
        }

        public void Dispose()
        {
            storage.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}

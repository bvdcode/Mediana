// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Streaming.Http
{
    internal class MultipartJpegStream(Stream stream, MediaBufferAllocator allocator,
        MultipartBoundary boundary, MjpegHttpOptions options) : IDisposable
    {
        private readonly MultipartInput input = new(stream, allocator);
        private bool first = true;
        private bool delimiterConsumed;
        private bool ended;

        public async ValueTask<MediaBuffer?> ReadAsync(CancellationToken token)
        {
            while (!ended)
            {
                if (!delimiterConsumed && !await ReadDelimiterAsync(token).ConfigureAwait(false))
                {
                    ended = true;
                    return null;
                }
                if (!first && !await input.EnsureAsync(1, token).ConfigureAwait(false))
                {
                    boundary.Recover("Motion JPEG input finished after an opening delimiter.");
                    ended = true;
                    return null;
                }
                first = false;
                delimiterConsumed = false;
                MultipartHeaders headers = await ReadHeadersAsync(token).ConfigureAwait(false);
                if (headers.Length == 0)
                {
                    boundary.SkipPart();
                    continue;
                }
                MediaBuffer body = headers.Length is int length
                    ? await input.ReadBodyAsync(length, token).ConfigureAwait(false)
                    : await ReadDelimitedAsync(token).ConfigureAwait(false);
                if (headers.Jpeg == true || headers.Jpeg is null && body.Memory.Span is [0xff, 0xd8, ..])
                {
                    return body;
                }
                body.Dispose();
                boundary.SkipPart();
            }
            return null;
        }

        private async ValueTask<bool> ReadDelimiterAsync(CancellationToken token)
        {
            int remaining = options.MaxHeaderBytes;
            while (true)
            {
                ReadOnlyMemory<byte> bytes = await input.ReadLineAsync(remaining, token).ConfigureAwait(false);
                if (bytes.IsEmpty)
                {
                    if (first) { throw new InvalidDataException("No multipart opening delimiter was found."); }
                    boundary.Recover("Motion JPEG input ended between parts without a closing delimiter.");
                    return false;
                }
                remaining -= bytes.Length;
                ReadOnlySpan<byte> line = boundary.Line(bytes.Span);
                if (boundary.TryMatch(line, first, out bool closing)) { return !closing; }
                if (!first && !line.IsEmpty)
                {
                    throw new InvalidDataException("Multipart Content-Length does not end at a delimiter.");
                }
            }
        }

        private async ValueTask<MultipartHeaders> ReadHeadersAsync(CancellationToken token)
        {
            MultipartHeaders headers = new();
            int remaining = options.MaxHeaderBytes;
            while (true)
            {
                ReadOnlyMemory<byte> bytes = await input.ReadLineAsync(remaining, token).ConfigureAwait(false);
                if (bytes.IsEmpty || bytes.Span[^1] != '\n')
                {
                    throw new EndOfStreamException("Truncated multipart headers.");
                }
                remaining -= bytes.Length;
                ReadOnlySpan<byte> line = boundary.Line(bytes.Span);
                if (line.IsEmpty) { return headers; }
                headers.Add(line, options.MaxFrameBytes);
            }
        }

        private async ValueTask<MediaBuffer> ReadDelimitedAsync(CancellationToken token)
        {
            using MediaBufferBuilder body = new(allocator);
            int required = boundary.Delimiter.Length + 3;
            while (await input.EnsureAsync(required, token).ConfigureAwait(false))
            {
                int index = input.Available.IndexOf("\n--"u8);
                if (index < 0)
                {
                    // Preserve the longest incomplete CRLF and delimiter prefix.
                    Append(body, input.Available.Length - 3);
                    continue;
                }
                int prefix = index > 0 && input.Available[index - 1] == '\r' ? 2 : 1;
                int length = index + 1 - prefix;
                if (length > 0) { Append(body, length); }
                if (!await IsDelimiterAsync(prefix, token).ConfigureAwait(false))
                {
                    Append(body, prefix);
                    continue;
                }
                if (prefix == 1) { boundary.AcceptBareNewline(); }
                input.Consume(prefix);
                ReadOnlyMemory<byte> bytes = await input.ReadLineAsync(options.MaxHeaderBytes, token).ConfigureAwait(false);
                if (!boundary.TryMatch(boundary.Line(bytes.Span), false, out ended))
                {
                    throw new InvalidDataException("Invalid multipart delimiter suffix.");
                }
                delimiterConsumed = true;
                if (body.Length == 0) { throw new InvalidDataException("A multipart JPEG body is empty."); }
                return body.Publish();
            }
            throw new EndOfStreamException("Motion JPEG input ended inside a part without a delimiter.");
        }

        private async ValueTask<bool> IsDelimiterAsync(int prefix, CancellationToken token)
        {
            int offset = prefix + boundary.Delimiter.Length;
            if (!await input.EnsureAsync(offset + 1, token).ConfigureAwait(false) ||
                !input.Available[prefix..].StartsWith(boundary.Delimiter))
            {
                return false;
            }
            byte suffix = input.Available[offset];
            if (suffix is (byte)'\n' or (byte)' ' or (byte)'\t') { return true; }
            if (suffix is not ((byte)'\r' or (byte)'-')) { return false; }
            return await input.EnsureAsync(offset + 2, token).ConfigureAwait(false) &&
                input.Available[offset + 1] == (suffix == '-' ? '-' : '\n');
        }

        private void Append(MediaBufferBuilder body, int count)
        {
            if (count > options.MaxFrameBytes - body.Length)
            {
                throw new InvalidDataException("A multipart body exceeds the configured byte budget.");
            }
            input.Available[..count].CopyTo(body.Append(count, count));
            input.Consume(count);
        }

        public void Dispose()
        {
            input.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}

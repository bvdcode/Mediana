// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Streaming.Http
{
    internal class MultipartInput(Stream stream, MediaBufferAllocator allocator) : IDisposable
    {
        private const int WindowSize = 16 * 1024;
        private readonly MediaBufferBuilder line = new(allocator);
        private readonly WritableMediaBuffer window = allocator.Allocate(WindowSize);
        private int start;
        private int end;
        private bool eof;

        public ReadOnlySpan<byte> Available => window.Span[start..end];

        public void Consume(int length) => start += length;

        public async ValueTask<bool> EnsureAsync(int minimum, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (end - start >= minimum) { return true; }
            if (eof) { return false; }
            if (start != 0)
            {
                Available.CopyTo(window.Span);
                end -= start;
                start = 0;
            }
            while (end < minimum)
            {
                int count = await stream.ReadAsync(window.Memory[end..], token).ConfigureAwait(false);
                if (count == 0)
                {
                    eof = true;
                    return false;
                }
                end += count;
            }
            return true;
        }

        // The returned window, including any line ending, is borrowed until the next read.
        public async ValueTask<ReadOnlyMemory<byte>> ReadLineAsync(int remaining, CancellationToken token)
        {
            line.Clear();
            while (await EnsureAsync(1, token).ConfigureAwait(false))
            {
                int newline = Available.IndexOf((byte)'\n');
                int count = newline < 0 ? end - start : newline + 1;
                if (count > remaining - line.Length)
                {
                    throw new InvalidDataException("The multipart header exceeds the configured byte budget.");
                }
                ReadOnlyMemory<byte> bytes = window.Memory.Slice(start, count);
                Consume(count);
                if (newline >= 0 && line.Length == 0) { return bytes; }
                bytes.Span.CopyTo(line.Append(count, count));
                if (newline >= 0) { break; }
            }
            return line.Memory;
        }

        public async ValueTask<MediaBuffer> ReadBodyAsync(int length, CancellationToken token)
        {
            if (length <= WindowSize)
            {
                using WritableMediaBuffer body = allocator.Allocate(length);
                int copy = Math.Min(Available.Length, length);
                Available[..copy].CopyTo(body.Span);
                Consume(copy);
                await stream.ReadExactlyAsync(body.Memory[copy..], token).ConfigureAwait(false);
                return body.Publish();
            }
            using MediaBufferBuilder data = new(allocator);
            while (data.Length < length)
            {
                if (!await EnsureAsync(1, token).ConfigureAwait(false))
                {
                    throw new EndOfStreamException("The multipart body ends before its declared length.");
                }
                int count = Math.Min(Available.Length, length - data.Length);
                Available[..count].CopyTo(data.Append(count, Math.Min(length, 2 * WindowSize)));
                Consume(count);
            }
            return data.Publish();
        }

        public void Dispose()
        {
            try { line.Dispose(); }
            finally { window.Dispose(); }
            GC.SuppressFinalize(this);
        }
    }
}

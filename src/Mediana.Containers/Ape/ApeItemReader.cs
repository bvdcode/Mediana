// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Ape
{
    internal class ApeItemReader(IByteSource source, Memory<byte> buffer, int length)
    {
        private ReadOnlyMemory<byte> available;
        internal int Remaining { get; private set; } = length;

        internal async ValueTask<ReadOnlyMemory<byte>> PeekAsync(int count, CancellationToken token)
        {
            int size = Math.Min(buffer.Length, Remaining);
            if (available.Length < Math.Min(count, size))
            {
                available.CopyTo(buffer);
                await source.ReadExactlyAsync(buffer[available.Length..size], token).ConfigureAwait(false);
                available = buffer[..size];
            }
            return available[..Math.Min(count, available.Length)];
        }

        internal void Advance(int count)
        {
            available = available[count..];
            Remaining -= count;
        }

        internal async ValueTask<ReadOnlyMemory<byte>> ReadValueAsync(int length, MediaBufferBuilder? text, CancellationToken token)
        {
            ReadOnlyMemory<byte> part = await PeekAsync(length, token).ConfigureAwait(false);
            if (part.Length == length)
            {
                Advance(length);
                return part;
            }
            text?.Clear();
            while (length > 0)
            {
                if (text is not null)
                {
                    part.Span.CopyTo(text.Append(part.Length, buffer.Length));
                }
                Advance(part.Length);
                length -= part.Length;
                part = await PeekAsync(length, token).ConfigureAwait(false);
            }
            return text?.Memory ?? default;
        }
    }
}

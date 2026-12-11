// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;

namespace Mediana.Containers.Ogg
{
    internal class OggPageWriter(Stream destination, uint serial, MediaBufferAllocator allocator) : IDisposable
    {
        private const int MaximumSegments = 255;
        private const int MaximumSegmentSize = 255;
        private const byte Continued = 1;
        private const byte Beginning = 2;
        private const byte End = 4;
        private uint sequence;
        private WritableMediaBuffer? buffer;

        public async ValueTask WritePacketAsync(ReadOnlyMemory<byte> data, long granule, bool beginning, bool end,
            CancellationToken token)
        {
            buffer ??= allocator.Allocate(OggPage.FixedHeaderBytes + MaximumSegments * (1 + MaximumSegmentSize));
            int segments = data.Length / MaximumSegmentSize + 1;
            int offset = 0;
            bool continued = false;
            while (segments != 0)
            {
                token.ThrowIfCancellationRequested();
                int count = Math.Min(segments, MaximumSegments);
                bool finishes = segments == count;
                int body = finishes ? data.Length - offset : count * MaximumSegmentSize;
                byte flags = 0;
                if (continued) { flags |= Continued; }
                if (beginning && !continued) { flags |= Beginning; }
                if (end && finishes) { flags |= End; }
                int length = BuildPage(buffer.Span, data.Span.Slice(offset, body), count, finishes ? granule : -1, flags);
                await destination.WriteAsync(buffer.Memory[..length], token).ConfigureAwait(false);
                offset += body;
                segments -= count;
                continued = true;
                sequence = unchecked(sequence + 1);
            }
        }

        private int BuildPage(Span<byte> page, ReadOnlySpan<byte> data, int segments, long granule, byte flags)
        {
            Span<byte> header = page[..OggPage.FixedHeaderBytes];
            header.Clear();
            "OggS"u8.CopyTo(header);
            header[5] = flags;
            BinaryPrimitives.WriteInt64LittleEndian(header[6..], granule);
            BinaryPrimitives.WriteUInt32LittleEndian(header[14..], serial);
            BinaryPrimitives.WriteUInt32LittleEndian(header[18..], sequence);
            header[26] = (byte)segments;
            Span<byte> lacing = page.Slice(OggPage.FixedHeaderBytes, segments);
            lacing.Fill(MaximumSegmentSize);
            lacing[^1] = (byte)(data.Length - (segments - 1) * MaximumSegmentSize);
            int body = OggPage.FixedHeaderBytes + segments;
            data.CopyTo(page[body..]);
            int length = body + data.Length;
            BinaryPrimitives.WriteUInt32LittleEndian(header[OggPage.ChecksumOffset..], OggCrc.Compute(page[..length]));
            return length;
        }

        public void Dispose()
        {
            WritableMediaBuffer? owned = buffer;
            buffer = null;
            owned?.Dispose();
        }
    }
}

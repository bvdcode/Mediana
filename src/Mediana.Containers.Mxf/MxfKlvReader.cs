// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal class MxfKlvReader(IRandomAccessByteSource source, Memory<byte> header)
    {
        internal const int MinimumHeaderBytes = 17;
        private const int TypicalKlvHeaderBytes = 20;
        private ReadOnlyMemory<byte> window;
        private long windowStart;

        internal void SetMetadataWindow(long position, ReadOnlyMemory<byte> bytes)
        {
            window = bytes;
            windowStart = position;
        }

        internal ReadOnlyMemory<byte> Cached(long position, int size)
        {
            long relative = position - windowStart;
            return relative >= 0 && relative <= window.Length - size ? window.Slice((int)relative, size) : default;
        }

        internal async ValueTask<MxfPartitionPack> ReadPartitionAsync(MxfKlvHeader klv, CancellationToken token)
        {
            if (klv.Size < MxfPartitionPack.PrefixBytes)
            {
                throw new InvalidDataException("Incomplete MXF partition pack.");
            }
            await source.ReadExactlyAtAsync(klv.Offset, header, token).ConfigureAwait(false);
            return MxfPartitionPack.Read(header.Span);
        }

        internal async ValueTask<MxfKlvHeader> ReadHeaderAsync(long position, long length, CancellationToken token,
            bool probePartition = false)
        {
            if (length - position < MinimumHeaderBytes)
            {
                throw new InvalidDataException("Truncated MXF KLV header.");
            }
            int prefix = (int)Math.Min(length - position, TypicalKlvHeaderBytes);
            ReadOnlyMemory<byte> key = Cached(position, prefix);
            if (key.IsEmpty)
            {
                await source.ReadExactlyAtAsync(position, header[..prefix], token).ConfigureAwait(false);
                key = header[..prefix];
            }
            MxfKlvHeader packet = MxfKlvHeader.ReadKey(key.Span);
            if (probePartition && !packet.IsPartition) { return packet; }
            if (position == 0 && !packet.IsHeader)
            {
                throw new InvalidDataException("Missing MXF header partition.");
            }
            position += MinimumHeaderBytes;
            ulong size = key.Span[16];
            if (size >= 128)
            {
                int width = (int)(size & 127);
                if (width is 0 or > 8 || width > length - position)
                {
                    throw new InvalidDataException("Invalid MXF BER length.");
                }
                if (width > prefix - MinimumHeaderBytes)
                {
                    int extra = width + MinimumHeaderBytes - prefix;
                    await source.ReadExactlyAtAsync(position - MinimumHeaderBytes + prefix, header.Slice(prefix, extra), token).ConfigureAwait(false);
                    key.Span.CopyTo(header.Span);
                    key = header[..(prefix + extra)];
                }
                size = 0;
                foreach (byte octet in key.Span.Slice(MinimumHeaderBytes, width))
                {
                    size = (size << 8) | octet;
                }
                position += width;
            }
            if (size > (ulong)(length - position))
            {
                throw new InvalidDataException("The MXF KLV value exceeds the file.");
            }
            return packet with { Offset = position, Size = (long)size };
        }
    }
}

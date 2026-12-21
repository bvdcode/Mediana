// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal class MxfKlvReader(IRandomAccessByteSource source, Memory<byte> header)
    {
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
            await source.ReadRequiredAtAsync(klv.Offset, header, token).ConfigureAwait(false);
            return MxfPartitionPack.Read(header.Span);
        }

        internal async ValueTask<MxfKlvHeader> ReadHeaderAsync(long position, long length, CancellationToken token,
            bool probePartition = false)
        {
            if (length - position < MxfKlvHeader.MinimumHeaderBytes)
            {
                throw new InvalidDataException("Truncated MXF KLV header.");
            }
            int prefix = (int)Math.Min(length - position, MxfKlvHeader.TypicalHeaderBytes);
            ReadOnlyMemory<byte> key = Cached(position, prefix);
            if (key.IsEmpty)
            {
                await source.ReadRequiredAtAsync(position, header[..prefix], token).ConfigureAwait(false);
                key = header[..prefix];
            }
            MxfKlvHeader packet = MxfKlvHeader.ReadKey(key.Span);
            if (probePartition && !packet.IsPartition) { return packet; }
            if (position == 0 && !packet.IsHeader)
            {
                throw new InvalidDataException("Missing MXF header partition.");
            }
            int required = MxfKlvHeader.HeaderSize(key.Span[16]);
            if (required > length - position)
            {
                throw new InvalidDataException("Invalid MXF BER length.");
            }
            if (required > prefix)
            {
                await source.ReadRequiredAtAsync(position + prefix, header[prefix..required], token).ConfigureAwait(false);
                key.Span.CopyTo(header.Span);
                key = header[..required];
            }
            return packet.WithValue(key.Span[..required], position, length);
        }
    }
}

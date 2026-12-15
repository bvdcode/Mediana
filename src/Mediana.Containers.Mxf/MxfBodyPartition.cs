// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Mxf
{
    internal class MxfBodyPartition(long position, long end, long streamOffset, uint index, MxfBodyPartition? next)
    {
        internal long Position { get; set; } = position;
        internal MxfKlvHeader Opening { get; set; }
        internal long End { get; } = end;
        internal long StreamOffset { get; } = streamOffset;
        internal uint Index { get; } = index;
        internal MxfBodyPartition? Next { get; } = next;

        internal static async ValueTask<MxfBodyPartition?> ReadChainAsync(MxfKlvReader reader, MxfPartitionPack first,
            long data, long length, CancellationToken token)
        {
            long position = first.Footer;
            MxfKlvHeader key = await reader.ReadHeaderAsync(position, length, token, probePartition: true).ConfigureAwait(false);
            if (!key.IsFooter || !key.IsClosed) { return null; }
            MxfPartitionPack footer = await reader.ReadPartitionAsync(key, token).ConfigureAwait(false);
            if (footer.Index == 0 && first.Index == 0 || footer.Offset != position || footer.HeaderBytes != 0 || footer.Body != 0)
            {
                return null;
            }
            MxfBodyPartition chain = new(key.End, length, 0, footer.Index, null);
            long previous = footer.Previous;
            long boundary = long.MaxValue;
            while (previous != first.Offset)
            {
                token.ThrowIfCancellationRequested();
                if (previous < data || previous >= position) { return null; }
                key = await reader.ReadHeaderAsync(previous, position, token, probePartition: true).ConfigureAwait(false);
                if (!key.IsBody || !key.IsClosed) { return null; }
                MxfPartitionPack pack = await reader.ReadPartitionAsync(key, token).ConfigureAwait(false);
                if (pack.Offset != previous || pack.HeaderBytes != 0 || pack.Body != first.Body ||
                    pack.BodyOffset == 0 || pack.BodyOffset >= (ulong)boundary || pack.Index != footer.Index)
                {
                    return null;
                }
                boundary = (long)pack.BodyOffset;
                chain = new(key.End, position, boundary, pack.Index, chain);
                position = previous;
                previous = pack.Previous;
            }
            return new(data, position, 0, first.Index, chain);
        }
    }
}

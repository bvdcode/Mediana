// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal class MxfAvcHeaderProbe(IRandomAccessByteSource source, MediaBufferAllocator allocator)
        : AvcHeaderProbe(source.ReadRequiredAtAsync, allocator)
    {
        private static int PrefixLength(in MxfPacket packet, bool first = false) =>
            Math.Min(packet.Length, first || packet.SequenceHeaderHint ? HeaderBytes : InitialSliceBytes);

        internal ValueTask PrepareClipAsync(PagedIndex<MxfPacket> packets, long index, MxfPacket packet,
            bool coalesceHeaders, CancellationToken token)
        {
            int prefixLength = PrefixLength(packet, index == 0);
            if (Contains(packet.Offset, prefixLength))
            {
                return default;
            }
            int length = coalesceHeaders
                ? PacketReadWindow.Measure(packets, index, packet.Offset, prefixLength, ReadAheadBytes,
                    static next => checked(next.Offset + PrefixLength(next)), token)
                : prefixLength;
            return ReadWindowAsync(packet.Offset, length, token);
        }

        internal async ValueTask<MxfExtent> ReadElementAsync(MxfExtent element, uint number, CancellationToken token)
        {
            int length = (int)Math.Min(element.Limit - element.Offset, MxfKlvHeader.TypicalHeaderBytes + InitialSliceBytes);
            await ReadWindowAsync(element.Offset, length, token).ConfigureAwait(false);
            ReadOnlySpan<byte> window = WindowAt(element.Offset)[..length];
            int required = MxfKlvHeader.HeaderSize(window[16]);
            if (required > length) { throw new InvalidDataException("Invalid MXF BER length."); }
            return MxfKlvHeader.ReadKey(window).WithValue(window[..required], element.Offset, element.Limit).Essence(number);
        }
    }
}

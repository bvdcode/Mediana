// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal class MxfAvcHeaderProbe(IRandomAccessByteSource source, MediaBufferAllocator allocator)
        : AvcHeaderProbe(source.ReadExactlyAtAsync, allocator)
    {
        private const int InitialSliceBytes = 24;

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

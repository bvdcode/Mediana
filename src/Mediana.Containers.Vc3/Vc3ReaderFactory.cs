// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Vc3
{
    /// <summary>Reads elementary VC-3 pictures. Timestamps require an explicitly supplied frame rate.</summary>
    public class Vc3ReaderFactory(FrameRate? frameRate = null) : IContainerReaderFactory
    {
        public string ImplementationId => "vc3.elementary.managed";
        public int ProbeLength => 0x2c;

        public bool CanRead(ReadOnlySpan<byte> prefix) => prefix.Length >= ProbeLength &&
            Vc3CodingUnitHeader.HasHeaderPrefix(prefix) &&
            BinaryPrimitives.ReadUInt32BigEndian(prefix[0x28..]) is >= 1235 and <= 1301;

        public async ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            frameRate?.Validate();
            byte[] prefix = new byte[Vc3CodingUnitHeader.RowIndexOffset];
            await source.ReadExactlyAsync(prefix, cancellationToken).ConfigureAwait(false);
            Vc3CodingUnitHeader header = Vc3CodingUnitHeader.Read(prefix);
            _ = Vc3Reader.GetPacketSize(header);
            return new Vc3Reader(source, allocator, header, prefix, frameRate);
        }
    }
}

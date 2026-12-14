// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Containers.G729
{
    /// <summary>Writes 8 kbps G.729 packets to a forward-only G.192 BIT stream.</summary>
    public class G729BitWriterFactory : IContainerWriterFactory
    {
        public string ImplementationId => "g729-bit.managed.writer";
        public string FormatId => "g729-bit";

        public IContainerWriter Create(Stream destination, IReadOnlyList<EncodedStreamInfo> streams, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(streams);
            ArgumentNullException.ThrowIfNull(allocator);
            if (!destination.CanWrite)
            {
                throw new NotSupportedException("G.729 BIT output requires a writable destination.");
            }
            if (streams.Count != 1 || streams[0].Kind != MediaKind.Audio || streams[0].CodecId != G729Speech.CodecId ||
                streams[0].Format != StreamFormats.G729Speech || !streams[0].Configuration.IsEmpty)
            {
                throw new NotSupportedException("G.729 BIT output requires one stream of packed 8 kbps speech frames.");
            }
            return new G729BitWriter(destination, streams[0].StreamIndex, allocator);
        }
    }
}

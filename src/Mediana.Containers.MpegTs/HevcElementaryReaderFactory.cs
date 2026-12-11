// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    /// <summary>Reads a forward-only HEVC Annex B stream with an opening base-layer SPS as untimed byte fragments.</summary>
    public class HevcElementaryReaderFactory : IContainerReaderFactory
    {
        public string ImplementationId => "hevc.managed";
        public int ProbeLength => 4096;

        public bool CanRead(ReadOnlySpan<byte> prefix) => !FindSequence(prefix).IsEmpty;

        public async ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            using WritableMediaBuffer header = allocator.Allocate(ProbeLength);
            int read = await ElementaryVideoReader.ReadOpeningAsync(source, header.Memory, CanRead, cancellationToken).ConfigureAwait(false);
            ReadOnlySpan<byte> sequence = FindSequence(header.Span[..read]);
            if (sequence.IsEmpty)
            {
                throw new InvalidDataException("The HEVC elementary stream requires an opening Annex B sequence parameter set.");
            }

            const string codec = HevcDecoderConfiguration.CodecId;
            EncodedStreamInfo stream = new(0, MediaKind.Video, codec, StreamFormats.HevcAnnexB, new(1, 1),
                sequence, VideoDisplayMatrix.Identity);
            using MediaBuffer ownedHeader = header.Publish();
            using MediaBuffer opening = ownedHeader.Slice(0, read);
            return new ElementaryVideoReader(source, allocator, stream, new(codec), opening);
        }

        private static ReadOnlySpan<byte> FindSequence(ReadOnlySpan<byte> data)
        {
            int offset = 0;
            while (AnnexBNalReader.Read(data, ref offset, complete: false, out Range range) == OperationStatus.Done)
            {
                ReadOnlySpan<byte> unit = data[range];
                if (!HevcNalHeader.TryRead(unit, out HevcNalHeader header))
                {
                    break;
                }
                if (!header.IsBaseLayer)
                {
                    continue;
                }
                if (!header.StartsAccessUnit)
                {
                    break;
                }
                if (header.Type == 33)
                {
                    return unit.Length >= 16 && header.TemporalId == 0 && ((unit[2] >> 1) & 7) < 7 ? unit : [];
                }
            }
            return [];
        }
    }
}

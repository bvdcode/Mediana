// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core;
using Mediana.Core.Video;
using Mediana.Execution;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Checks one indexed video packet for a self-contained codec restart using only packet ranges.
        /// Inconclusive means the reader, codec or packet headers could not establish independence.
        /// This checks the restart point, while interval copy also checks presentation order and the closing boundary.</summary>
        public Task<RandomAccessInspection> InspectRandomAccessAsync(ContainerSession container, int streamIndex,
            long packetIndex, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(container);
            return container.UseIndexedReaderAsync(async reader =>
            {
                EncodedStreamInfo stream = reader.Streams.SingleOrDefault(item => item.StreamIndex == streamIndex)
                    ?? throw new ArgumentOutOfRangeException(nameof(streamIndex));
                if (stream.Kind != MediaKind.Video)
                {
                    throw new ArgumentException("Random access inspection requires a video stream.", nameof(streamIndex));
                }
                cancellationToken.ThrowIfCancellationRequested();
                ArgumentOutOfRangeException.ThrowIfNegative(packetIndex);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(packetIndex, reader.GetPacketCount(streamIndex));
                IVideoDecoderFactory? factory = null;
                foreach (IVideoDecoderFactory candidate in decoders)
                {
                    if (candidate.CodecId == stream.CodecId && candidate.GetUnsupportedReason(stream) is null)
                    {
                        if (factory is not null)
                        {
                            return RandomAccessInspection.Inconclusive;
                        }
                        factory = candidate;
                    }
                }
                if (factory is not IRandomAccessDecoderFactory access)
                {
                    return RandomAccessInspection.Inconclusive;
                }
                return await IndexedRandomAccessInspection.InspectAsync(reader, streamIndex, packetIndex,
                    access.CreateRandomAccessInspector(stream), container.Allocator, cancellationToken).ConfigureAwait(false);
            });
        }
    }
}

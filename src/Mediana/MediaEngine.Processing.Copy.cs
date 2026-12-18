// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana
{
    public partial class MediaEngine
    {
        internal async ValueTask<ProcessedMediaTrack> OpenCopyTrackAsync(PacketCopyRequest request, MediaTrackInput input, CancellationToken token)
        {
            EncodedStreamInfo stream = input.Select(request.InputStreamIndex);
            IndexedPacketRange range = new(0, input.Reader.GetPacketCount(stream.StreamIndex));
            if (request.PlannedRange is IndexedPacketRange planned)
            {
                range = planned;
            }
            else if ((request.Selection ?? input.Selection) is MediaTimeRange selection)
            {
                range = await PlanCopyRangeAsync(input.Reader, stream, selection, request.Alignment,
                    input.Budget, input.InputAllocator, token).ConfigureAwait(false);
            }
            IndexedCopySource source = new(input.Reader, stream.StreamIndex, request.OutputStreamIndex, range.FirstPacket,
                range.PacketCount, input.Budget, input.IndexedReadGate, request.OpeningFormat);
            return new(source, () => new(stream.StreamIndex, source.Stream, 0, 0, 0, 0, null, null));
        }

        internal ValueTask<IndexedPacketRange> PlanCopyRangeAsync(IIndexedContainerReader reader, EncodedStreamInfo stream,
            MediaTimeRange selection, PacketCopyAlignment alignment, MediaReadBudget? budget, Core.Memory.MediaBufferAllocator allocator,
            CancellationToken token)
        {
            if (reader is not IIndexedPacketTimingReader timing)
            {
                throw new NotSupportedException("Interval copy requires indexed packet clocks.");
            }
            IRandomAccessInspector? inspector = null;
            if (stream.Kind == MediaKind.Video)
            {
                inspector = (GetVideoDecoderFactory(stream) as IRandomAccessDecoderFactory)?.CreateRandomAccessInspector(stream)
                    ?? throw new NotSupportedException("Video interval copy requires codec restart inspection.");
            }
            return IndexedCopyPlanner.CreateAsync(timing, stream.StreamIndex, selection, alignment, inspector, budget, allocator, token);
        }
    }
}

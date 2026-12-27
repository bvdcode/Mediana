// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.Processing;

namespace Mediana
{
    public partial class MediaEngine
    {
        private async ValueTask<VideoPresentationReader> OpenVideoPresentationAsync(VideoEncodingRequest request,
            MediaTrackInput input, EncodedStreamInfo stream, MediaTimeRange? selection, MediaTimeRange? sourcePresentation,
            CancellationToken token)
        {
            IndexedVideoContinuation? continuation = input.Continuation;
            MediaDecodePipeline<VideoFrame> pipeline = await OpenVideoPipelineAsync(input, stream, token).ConfigureAwait(false);
            if (request.DiscardUnusedPreroll && selection is MediaTimeRange presentationRange)
            {
                pipeline.SetVideoPresentationStart(presentationRange.Start);
            }
            return input.Resources.OwnAsync(new VideoPresentationReader(ReadDecodedAsync, selection,
                request.IntervalAlignment, sourcePresentation)
            {
                IntervalBoundaryReached = continuation is null ? null : continuation.RetainBoundary
            });

            async ValueTask<VideoFrame?> ReadDecodedAsync(CancellationToken cancellationToken)
            {
                input.Budget.CountFrameRead();
                return continuation?.TakeBoundary() ?? await pipeline.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        private async ValueTask<MediaDecodePipeline<VideoFrame>> OpenVideoPipelineAsync(MediaTrackInput input,
            EncodedStreamInfo stream, CancellationToken token)
        {
            IndexedVideoContinuation? continuation = input.Continuation;
            if (continuation?.Decoder is { } resumed)
            {
                if (!continuation.HasBoundary && input.Selection is MediaTimeRange target)
                {
                    await resumed.AdvanceVideoAsync(target.Start, token).ConfigureAwait(false);
                }
                return resumed;
            }

            MediaDecodePipeline<VideoFrame> pipeline = CreateProcessingDecoder(stream, decoders, input);
            if (continuation is null)
            {
                input.Resources.Own(pipeline);
            }
            else
            {
                continuation.Decoder = pipeline;
            }
            if (input.Selection is MediaTimeRange requested)
            {
                await pipeline.SeekAsync(requested.Start, token).ConfigureAwait(false);
            }
            return pipeline;
        }

        internal Task<VideoFormat> ReadOpeningFormatAsync(ContainerSession container, EncodedStreamInfo stream,
            CancellationToken cancellationToken) => container.UseIndexedReaderAsync(reader =>
                ReadOpeningFormatAsync(reader, stream, container.Allocator, container.Options, cancellationToken));

        internal async Task<VideoFormat> ReadOpeningFormatAsync(IIndexedContainerReader reader, EncodedStreamInfo stream,
            MediaBufferAllocator allocator, MediaOpenOptions options, CancellationToken cancellationToken)
        {
            using MediaDecodePipeline<VideoFrame> pipeline = CreateTrackDecoder(stream, decoders, reader,
                allocator, new MediaReadBudget(options.MaxPacketReads, options.MaxFrameReads));
            using VideoFrame frame = await pipeline.ReadAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The selected track has no decoded video frames.");
            return frame.Format;
        }

        private static MediaDecodePipeline<TFrame> CreateProcessingDecoder<TFrame>(EncodedStreamInfo stream,
            IReadOnlyList<IDecoderFactory<TFrame>> factories, MediaTrackInput input) where TFrame : class, IDisposable =>
            CreateTrackDecoder(stream, factories, input.Reader, input.InputAllocator,
                sharedReadBudget: input.Budget, indexedReadGate: input.IndexedReadGate);

        private static MediaDecodePipeline<TFrame> CreateTrackDecoder<TFrame>(EncodedStreamInfo stream,
            IReadOnlyList<IDecoderFactory<TFrame>> factories, IContainerReader reader, MediaBufferAllocator allocator,
            MediaReadBudget? sharedReadBudget = null, long? maxPacketReads = null, SemaphoreSlim? indexedReadGate = null)
            where TFrame : class, IDisposable
        {
            IDecoderFactory<TFrame> factory = SelectDecoder(stream, factories);
            IMediaCodec<MediaPacket, TFrame> decoder = factory.Create(stream, allocator);
            bool owned = false;
            try
            {
                IRandomAccessInspector? inspector = reader is IIndexedContainerReader
                    ? (factory as IRandomAccessDecoderFactory)?.CreateRandomAccessInspector(stream) : null;
                MediaDecodePipeline<TFrame> pipeline = new(reader, decoder, stream.StreamIndex, maxPacketReads,
                    inspector, sharedReadBudget, indexedReadGate);
                owned = true;
                return pipeline;
            }
            finally { if (!owned) { decoder.Dispose(); } }
        }
    }
}

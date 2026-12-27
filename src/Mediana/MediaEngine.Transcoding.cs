// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.IO;
using Mediana.Processing.Audio;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Decodes, optionally resizes and encodes one video stream using registered codec and muxer factories.
        /// Borrows source, destination and allocator. Input allocations share its budget and retain their configured local limit.
        /// Requires an indexed container; derives an exact presentation clock and prepares changing decoded formats
        /// for one fixed encoder format. Applies declared display orientation without discarding audio implicitly.
        /// Failed output must be discarded.</summary>
        public async Task<MediaOperationProgress> TranscodeVideoAsync(IByteSource source, Stream destination,
            string codecId, string containerFormatId, MediaBufferAllocator allocator, VideoTranscodeOptions? options = null,
            Action<MediaOutputProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            ValidateDestination(destination);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new();
            ValidateVideoTranscodeOptions(options);
            await using ContainerSession container = await OpenTranscodeContainerAsync(source, allocator, options.Input,
                options.OmitAudio, options.StreamIndex, cancellationToken).ConfigureAwait(false);
            (IIndexedContainerReader indexed, EncodedStreamInfo stream) = SelectVideoTranscodeStream(container, options);
            VideoEncodingRequest request = CreateVideoTranscodeRequest(options, stream.StreamIndex, codecId);
            await using MediaProcessingSession session = await OpenProcessingCoreAsync(indexed, [request], allocator, container.Allocator,
                new() { Input = options.Input }, cancellationToken).ConfigureAwait(false);
            MediaDuration? totalDuration = (indexed as IContainerPresentationReader)?.GetPresentationRange(stream.StreamIndex, cancellationToken)?.Duration
                ?? stream.CodedDuration;
            using CountingWriteStream output = new(destination);
            await using IContainerWriter writer = CreateContainerWriter(containerFormatId, output, session.Streams, allocator);
            await session.WriteAsync(writer, progress is null ? null : Observe, cancellationToken).ConfigureAwait(false);
            MediaOperationProgress result = session.GetSingleTrackProgress(true);
            progress?.Invoke(new(result.ProcessedDuration, output.BytesWritten, true, totalDuration));
            return result;

            void Observe(MediaPacket _) => progress?.Invoke(new(session.GetSingleTrackProgress(false).ProcessedDuration,
                output.BytesWritten, false, totalDuration));
        }

        private static void ValidateVideoTranscodeOptions(VideoTranscodeOptions options)
        {
            if (options.MaximumWidth is < 2 || options.MaximumHeight is < 2)
            {
                throw new ArgumentOutOfRangeException(nameof(options));
            }
            if (options.ParallelVideoFrameCapacity is int capacity)
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity, nameof(options.ParallelVideoFrameCapacity));
            }
        }

        private ValueTask<ContainerSession> OpenTranscodeContainerAsync(IByteSource source, MediaBufferAllocator allocator,
            MediaOpenOptions input, bool omitAudio, int? streamIndex, CancellationToken cancellationToken) => omitAudio
                ? OpenContainerForStreamAsync(source, allocator, input, new(MediaKind.Video, streamIndex), cancellationToken)
                : OpenContainerAsync(source, allocator, input, cancellationToken);

        private static (IIndexedContainerReader Reader, EncodedStreamInfo Stream) SelectVideoTranscodeStream(
            ContainerSession container, VideoTranscodeOptions options)
        {
            if (!options.OmitAudio && container.Streams.Any(stream => stream.Kind == MediaKind.Audio))
            {
                throw new NotSupportedException("The input contains audio. Video-only encoding requires explicitly omitting audio tracks.");
            }
            if (container.Reader is not IIndexedContainerReader indexed)
            {
                throw new NotSupportedException("Video encoding requires an indexed container reader.");
            }
            return (indexed, SelectVideoStream(container, options.StreamIndex));
        }

        private VideoEncodingRequest CreateVideoTranscodeRequest(VideoTranscodeOptions options, int streamIndex, string codecId) =>
            new(streamIndex, 0, FindOutput(videoEncoders, codecId), options)
            {
                BufferPreparedFrames = options.BufferPreparedFrames || options.ParallelVideoFrameCapacity.HasValue,
                IndependentGroupFrameCapacity = options.ParallelVideoFrameCapacity
            };

        private static EncodedStreamInfo SelectVideoStream(ContainerSession container, int? streamIndex)
        {
            if (streamIndex is < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(streamIndex));
            }
            return container.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Video &&
                (streamIndex is null || stream.StreamIndex == streamIndex))
                ?? throw new NotSupportedException("The input contains no matching video stream.");
        }

        /// <summary>Decodes and prepares mono/stereo Float32 PCM for a registered encoder and muxer.
        /// Borrows source, destination and allocator; explicitly selected output channels use normalized downmix coefficients.</summary>
        public async Task<AudioTranscodeResult> TranscodeAudioAsync(IByteSource source, Stream destination,
            string codecId, string containerFormatId, MediaBufferAllocator allocator, AudioTranscodeOptions? options = null,
            Action<MediaOutputProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            ValidateDestination(destination);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new();
            if (options.SampleRate is int requestedRate)
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requestedRate);
            }
            await using PreparedAudioSource session = await PreparedAudioSource.OpenAsync(this, source, allocator, options, cancellationToken).ConfigureAwait(false);
            return await TranscodePreparedAsync(session, destination, codecId, containerFormatId, allocator, options,
                progress, cancellationToken).ConfigureAwait(false);
        }

        internal async Task<AudioTranscodeResult> TranscodePreparedAsync(PreparedAudioSource session, Stream destination,
            string codecId, string containerFormatId, MediaBufferAllocator allocator, AudioTranscodeOptions options,
            Action<MediaOutputProgress>? progress, CancellationToken cancellationToken)
        {
            int outputRate = options.SampleRate ?? session.Format.SampleRate;
            await using PreparedAudioTranscodeReader input = await PreparedAudioTranscodeReader.OpenAsync(session,
                outputRate, allocator, cancellationToken).ConfigureAwait(false);
            MediaTimestamp timestamp = input.Opening.Timestamp
                ?? throw new NotSupportedException("Audio encoding requires known PCM timestamps.");
            TimeBase clock = TimeBase.Common(timestamp.ReduceClock().TimeBase, new TimeBase(1, outputRate));
            using IMediaEncoder<AudioFrame> encoder = CreateAudioEncoder(codecId, input.Opening.Format, clock, allocator);
            using CountingWriteStream output = new(destination);
            await using IContainerWriter writer = CreateContainerWriter(containerFormatId, output, [encoder.Stream], allocator);
            MediaOperationProgress result = await MediaOperations.EncodeAudioAsync(input.ReadAsync, encoder, writer,
                update => progress?.Invoke(new(update.ProcessedDuration, output.BytesWritten, update.IsComplete, session.Stream.CodedDuration)),
                cancellationToken).ConfigureAwait(false);
            IAudioEncoderTiming? timing = encoder as IAudioEncoderTiming;
            return new(input.Samples, result, timing?.PrimingSamples, timing?.PaddingSamples);
        }

        /// <summary>Copies selected compressed streams using registered container factories. Null selection chooses audio and video.
        /// Borrows source, destination and output allocator. Writers validate codec compatibility before packet reading.</summary>
        public async Task<MediaOperationProgress> RemuxAsync(IByteSource source, Stream destination, string containerFormatId,
            MediaBufferAllocator allocator, IReadOnlyCollection<int>? streamIndices = null, MediaOpenOptions? options = null,
            Action<MediaOutputProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            ValidateDestination(destination);
            ArgumentNullException.ThrowIfNull(allocator);
            await using ContainerSession reader = await OpenContainerAsync(source, allocator, options ?? new(), cancellationToken).ConfigureAwait(false);
            EncodedStreamInfo[] selected = SelectRemuxStreams(reader, streamIndices);
            using CountingWriteStream output = new(destination);
            await using IContainerWriter writer = CreateContainerWriter(containerFormatId, output, selected, allocator);
            int[] indices = selected.Select(stream => stream.StreamIndex).ToArray();
            if (reader.Reader is IIndexedDecodeTimingReader indexed && CanRemuxIndexed(indexed, indices, cancellationToken))
            {
                return await RemuxIndexedAsync(indexed, writer, indices, new MediaReadBudget(reader.Options.MaxPacketReads),
                    Report, cancellationToken).ConfigureAwait(false);
            }
            return await MediaOperations.CopyAsync(reader, writer, indices, Report, cancellationToken).ConfigureAwait(false);

            void Report(MediaOperationProgress update) => progress?.Invoke(new(update.ProcessedDuration, output.BytesWritten,
                update.IsComplete, reader.Info.DeclaredDuration));
        }

        private static EncodedStreamInfo[] SelectRemuxStreams(ContainerSession reader, IReadOnlyCollection<int>? streamIndices)
        {
            if (streamIndices is not null && (streamIndices.Count == 0 || streamIndices.Distinct().Count() != streamIndices.Count))
            {
                throw new ArgumentException("Select unique existing streams.", nameof(streamIndices));
            }
            EncodedStreamInfo[] selected = streamIndices is null
                ? reader.Streams.Where(stream => stream.Kind is MediaKind.Audio or MediaKind.Video).ToArray()
                : streamIndices.Select(index => reader.Streams.SingleOrDefault(stream => stream.StreamIndex == index)
                    ?? throw new ArgumentException("The requested stream does not exist.", nameof(streamIndices))).ToArray();
            if (selected.Length == 0)
            {
                throw new NotSupportedException("The input contains no selected audio or video streams.");
            }
            return selected;
        }

        private static bool CanRemuxIndexed(IIndexedDecodeTimingReader reader, IReadOnlyList<int> streams,
            CancellationToken cancellationToken)
        {
            return streams.All(index => reader.GetPacketCount(index) == 0 ||
                reader.GetDecodeTime(index, 0, cancellationToken) is not null);
        }

        private static async Task<MediaOperationProgress> RemuxIndexedAsync(IIndexedContainerReader reader, IContainerWriter writer,
            int[] streams, MediaReadBudget budget, Action<MediaOperationProgress> progress, CancellationToken token)
        {
            List<IEncodedPacketSource> sources = new(streams.Length);
            try
            {
                foreach (int stream in streams)
                {
                    sources.Add(new IndexedCopySource(reader, stream, stream, 0, reader.GetPacketCount(stream), budget));
                }
                long packets = 0;
                long bytes = 0;
                await MediaPacketMerge.WriteAsync(sources, writer, packet =>
                {
                    packets = checked(packets + 1);
                    bytes = checked(bytes + packet.Data.Length);
                    progress(new(0, packets, bytes, null, false));
                }, token).ConfigureAwait(false);
                MediaOperationProgress result = new(0, packets, bytes, null, true);
                progress(result);
                return result;
            }
            finally
            {
                foreach (IEncodedPacketSource source in sources)
                {
                    await source.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }
}

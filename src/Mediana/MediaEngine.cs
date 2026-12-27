// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Core.Audio;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana
{
    /// <summary>Immutable module registry. Factories must be safe for concurrent creation of independent sessions.</summary>
    public partial class MediaEngine
    {
        private readonly IContainerReaderFactory[] containers;
        private readonly IVideoDecoderFactory[] decoders;
        private readonly IImageDecoder[] imageDecoders;
        private readonly IImageInspector[] imageInspectors;
        private readonly ImageDecodeContext imageContext;
        private readonly IAudioDecoderFactory[] audioDecoders;
        private readonly Dictionary<string, IStreamMetadataReader> metadataReaders;

        internal MediaEngine(IContainerReaderFactory[] containers, IVideoDecoderFactory[] decoders, IAudioDecoderFactory[] audioDecoders,
            IStreamMetadataReader[] metadataReaders, IImageDecoder[] imageDecoders,
            IAudioEncoderFactory[] audioEncoders, IVideoEncoderFactory[] videoEncoders, IContainerWriterFactory[] writers, MediaResourceSet resources, IImageInspector[] imageInspectors)
        {
            this.containers = containers;
            this.audioEncoders = audioEncoders.ToDictionary(item => item.CodecId, StringComparer.Ordinal);
            this.videoEncoders = videoEncoders.ToDictionary(item => item.CodecId, StringComparer.Ordinal);
            this.writers = writers.ToDictionary(item => item.FormatId, StringComparer.Ordinal);
            this.imageDecoders = imageDecoders;
            this.imageInspectors = imageInspectors;
            ImageInspectorImplementations = Array.AsReadOnly(imageInspectors.Select(item => item.ImplementationId).ToArray());
            imageContext = new(imageDecoders, resources: resources);
            ImageProbeLength = imageDecoders.Length == 0 ? 0 : imageDecoders.Max(item => item.ProbeLength);
            ImageInspectionProbeLength = Math.Max(ImageProbeLength, imageInspectors.Select(item => item.ProbeLength).DefaultIfEmpty().Max());
            ImageDecoderImplementations = Array.AsReadOnly(imageDecoders.Select(item => item.ImplementationId).ToArray());
            this.decoders = decoders;
            this.audioDecoders = audioDecoders;
            this.metadataReaders = metadataReaders.ToDictionary(item => item.CodecId, StringComparer.Ordinal);
            StreamMetadataReaderImplementations = Array.AsReadOnly(metadataReaders.Select(item => item.ImplementationId).ToArray());
            AudioDecoderImplementations = Array.AsReadOnly(audioDecoders.Select(item => item.ImplementationId).ToArray());
            ContainerImplementations = Array.AsReadOnly(containers.Select(item => item.ImplementationId).ToArray());
            VideoDecoderImplementations = Array.AsReadOnly(decoders.Select(item => item.ImplementationId).ToArray());
        }

        /// <summary>Maximum prefix length requested by registered image recognizers, or zero when none are registered.</summary>
        public int ImageProbeLength { get; }
        public int ImageInspectionProbeLength { get; }
        public IReadOnlyList<string> ImageInspectorImplementations { get; }
        public IReadOnlyList<string> ImageDecoderImplementations { get; }
        public IReadOnlyList<string> StreamMetadataReaderImplementations { get; }
        public IReadOnlyList<string> ContainerImplementations { get; }
        public IReadOnlyList<string> VideoDecoderImplementations { get; }
        public IReadOnlyList<string> AudioDecoderImplementations { get; }

        /// <summary>Resolve a video decoder using the same configuration checks as a video session.</summary>
        public IVideoDecoderFactory GetVideoDecoderFactory(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video)
            {
                throw new ArgumentException("Select a video stream.", nameof(stream));
            }
            return (IVideoDecoderFactory)SelectDecoder<VideoFrame>(stream, decoders);
        }

        /// <summary>Resolve the registered decoder using the same configuration checks as an audio session.</summary>
        public IAudioDecoderFactory GetAudioDecoderFactory(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Audio) { throw new ArgumentException("Select an audio stream.", nameof(stream)); }
            return (IAudioDecoderFactory)SelectDecoder<AudioFrame>(stream, audioDecoders);
        }

        /// <summary>Opens the explicitly selected stream. Borrows the byte source until the returned session is disposed.
        /// Sequential sources are consumed even on failure. Random access sources open at their origin
        /// without changing the caller's sequential position. No temporary file is used.</summary>
        public ValueTask<VideoSession> OpenVideoAsync(IByteSource source, int streamIndex,
            MediaOpenOptions? options = null, CancellationToken cancellationToken = default) =>
            OpenVideoCoreAsync(source, streamIndex, options, cancellationToken);

        /// <summary>Opens the first video stream in container order. Borrows the source until session disposal.</summary>
        public ValueTask<VideoSession> OpenVideoAsync(IByteSource source,
            MediaOpenOptions? options = null, CancellationToken cancellationToken = default) =>
            OpenVideoCoreAsync(source, null, options, cancellationToken);

        private async ValueTask<VideoSession> OpenVideoCoreAsync(IByteSource source, int? streamIndex,
            MediaOpenOptions? options, CancellationToken cancellationToken)
        {
            options ??= new();
            VideoSessionBufferPool pool = new(options.BufferBudgetBytes);
            bool transferred = false;
            try
            {
                MediaBufferAllocator allocator = MediaBufferAllocator.FromArrayPool(long.MaxValue, pool);
                MediaDecodeSession<VideoFrame> session = await OpenCoreAsync(source, streamIndex, MediaKind.Video,
                    decoders, options, cancellationToken, allocator, pool).ConfigureAwait(false);
                VideoSession video = new(session);
                transferred = true;
                return video;
            }
            finally
            {
                if (!transferred)
                {
                    pool.Dispose();
                }
            }
        }

        /// <summary>Opens the selected audio stream. Borrows the source; frames belong to the caller.
        /// Sequential sources are consumed on failure. Random access opening preserves the caller's cursor.</summary>
        public async ValueTask<AudioSession> OpenAudioAsync(IByteSource source, int streamIndex,
            MediaOpenOptions? options = null, CancellationToken cancellationToken = default) =>
            new(await OpenCoreAsync(source, streamIndex, MediaKind.Audio, audioDecoders, options, cancellationToken).ConfigureAwait(false));

        /// <summary>Opens the first audio stream in container order. Borrows the source; returned frames belong to the caller.</summary>
        public async ValueTask<AudioSession> OpenAudioAsync(IByteSource source,
            MediaOpenOptions? options = null, CancellationToken cancellationToken = default) =>
            new(await OpenCoreAsync(source, null, MediaKind.Audio, audioDecoders, options, cancellationToken).ConfigureAwait(false));

        private async ValueTask<MediaDecodeSession<TFrame>> OpenCoreAsync<TFrame>(IByteSource source, int? streamIndex,
            MediaKind kind, IReadOnlyList<IDecoderFactory<TFrame>> factories, MediaOpenOptions? options, CancellationToken cancellationToken,
            MediaBufferAllocator? allocator = null, IDisposable? ownedStorage = null)
            where TFrame : class, IDisposable
        {
            ContainerStreamSelection selection = new(kind, streamIndex);
            ContainerSession container = await OpenContainerForStreamAsync(source, allocator, options,
                selection, cancellationToken).ConfigureAwait(false);
            bool transferred = false;
            try
            {
                MediaDecodeSession<TFrame> session = CreateDecodeSession(container, selection, factories,
                    cancellationToken, ownedStorage: ownedStorage);
                transferred = true;
                return session;
            }
            finally
            {
                if (!transferred) { await container.DisposeAsync().ConfigureAwait(false); }
            }
        }

        private static MediaDecodeSession<TFrame> CreateDecodeSession<TFrame>(ContainerSession container, ContainerStreamSelection selection,
            IReadOnlyList<IDecoderFactory<TFrame>> factories, CancellationToken cancellationToken,
            bool ownsContainer = true, IDisposable? ownedStorage = null)
            where TFrame : class, IDisposable
        {
            IContainerReader reader = container.Reader;
            MediaBufferAllocator allocator = container.Allocator;
            MediaOpenOptions options = container.Options;
            IMediaCodec<MediaPacket, TFrame>? decoder = null;
            MediaDecodePipeline<TFrame>? pipeline = null;
            bool transferred = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                EncodedStreamInfo stream = ResolveStream(reader, selection);
                IDecoderFactory<TFrame> decoderFactory = SelectDecoder(stream, factories);
                decoder = decoderFactory.Create(stream, allocator);
                IRandomAccessInspector? inspector = CreateRandomAccessInspector(reader, decoderFactory, stream);
                pipeline = new MediaDecodePipeline<TFrame>(reader, decoder, stream.StreamIndex, options.MaxPacketReads, inspector);
                DecodedFrameReader<TFrame> frames = CreateFrameReader(reader, pipeline, stream, options, cancellationToken);
                MediaDecodeSession<TFrame> session = new(container, frames, stream, ownsContainer, ownedStorage);
                cancellationToken.ThrowIfCancellationRequested();
                transferred = true;
                return session;
            }
            finally
            {
                if (!transferred)
                {
                    if (pipeline is not null) { pipeline.Dispose(); }
                    else { decoder?.Dispose(); }
                }
            }
        }

        private static EncodedStreamInfo ResolveStream(IContainerReader reader, ContainerStreamSelection selection)
        {
            EncodedStreamInfo? stream = selection.Find(reader.Streams);
            if (stream is not null)
            {
                return stream;
            }
            if (selection.StreamIndex is not int index)
            {
                throw new NotSupportedException($"The input contains no {selection.Kind} stream.");
            }
            if (reader.Streams.Any(item => item.StreamIndex == index))
            {
                throw new NotSupportedException($"Stream {index} is not a {selection.Kind} stream.");
            }
            throw new ArgumentException($"Stream {index} does not exist.", nameof(selection));
        }

        private static IRandomAccessInspector? CreateRandomAccessInspector<TFrame>(IContainerReader reader,
            IDecoderFactory<TFrame> decoderFactory, EncodedStreamInfo stream)
            where TFrame : class, IDisposable
        {
            if (reader is IIndexedContainerReader && decoderFactory is IRandomAccessDecoderFactory randomAccessFactory)
            {
                return randomAccessFactory.CreateRandomAccessInspector(stream);
            }
            return null;
        }

        private static DecodedFrameReader<TFrame> CreateFrameReader<TFrame>(IContainerReader reader,
            MediaDecodePipeline<TFrame> pipeline, EncodedStreamInfo stream, MediaOpenOptions options,
            CancellationToken cancellationToken)
            where TFrame : class, IDisposable
        {
            MediaReadBudget? budget = options.MaxFrameReads is long limit ? new(maximumFrames: limit) : null;
            MediaTimeRange? presentationRange = (options.AlignVideoToFirstFrame || options.ClipVideoToPresentationRange) &&
                stream.Kind == MediaKind.Video
                    ? (reader as IContainerPresentationReader)?.GetPresentationRange(stream.StreamIndex, cancellationToken)
                    : null;
            return DecodedFrameReader<TFrame>.Create(pipeline, budget, presentationRange,
                options.ClipVideoToPresentationRange);
        }

        private static IDecoderFactory<TFrame> SelectDecoder<TFrame>(EncodedStreamInfo stream, IReadOnlyList<IDecoderFactory<TFrame>> factories)
            where TFrame : class, IDisposable
        {
            IDecoderFactory<TFrame>? selected = null;
            List<string> reasons = [];
            foreach (IDecoderFactory<TFrame> factory in factories)
            {
                if (factory.CodecId != stream.CodecId)
                {
                    continue;
                }
                string? reason = factory.GetUnsupportedReason(stream);
                if (reason is not null)
                {
                    reasons.Add($"{factory.ImplementationId}: {reason}");
                    continue;
                }
                if (selected is not null)
                {
                    throw new NotSupportedException("Multiple decoders match; register a single implementation for this configuration.");
                }
                selected = factory;
            }
            if (selected is null)
            {
                string detail = reasons.Count == 0 ? "No matching decoder is registered." : string.Join("; ", reasons);
                throw new NotSupportedException(
                    $"{stream.Kind} stream {stream.StreamIndex}: No decoder supports codec '{stream.CodecId}'. {detail}");
            }
            return selected;
        }
    }
}

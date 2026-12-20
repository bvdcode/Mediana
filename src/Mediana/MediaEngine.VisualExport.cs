// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;
using Mediana.Processing;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Exports one image, document page, animation frame or selected video frame as sRGB.
        /// Borrows source, destination, encoder and allocator. Failed output must be discarded.</summary>
        public async Task<VisualExportResult> ExportPreviewAsync(IByteSource source, Stream destination, IImageEncoder encoder,
            MediaBufferAllocator allocator, VisualExportOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(encoder);
            ValidateDestination(destination);
            options ??= new(); options.Validate();
            VisualOpenOptions input = options.Input with
            {
                ReadImageSequence = false,
                Request = options.Input.Request with
                {
                    WarningHandler = options.Input.Request.WarningHandler + options.WarningHandler,
                    PreferredPixelFormat = options.Input.Request.PreferredPixelFormat ??
                        (encoder.Features.HasFlag(ImageEncoderFeatures.Bilevel1) ? VideoPixelFormat.Bilevel1 : null)
                }
            };
            await using VisualSession session = await OpenVisualAsync(source, allocator, input, cancellationToken).ConfigureAwait(false);
            return await ExportVisualFrameAsync(session, destination, encoder, allocator, options, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Exports a video frame at or after the requested elapsed presentation time from an open indexed container.
        /// Uses the container's index and opening memory and read limits. Borrows the container, encoder and destination.
        /// The operation preserves sequential cursors and cannot overlap other operations on the same container.</summary>
        public Task<VisualExportResult> ExportPreviewAsync(ContainerSession container, Stream destination,
            IImageEncoder encoder, VisualExportOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(container);
            ArgumentNullException.ThrowIfNull(encoder);
            ValidateDestination(destination);
            options ??= new();
            options.Validate();
            ValidateVideoVisualRequest(options.Input);
            return container.UseIndexedReaderAsync(async _ =>
            {
                ContainerStreamSelection selection = new(MediaKind.Video, options.Input.StreamIndex);
                await using VideoSession video = new(CreateDecodeSession(container, selection, decoders,
                    cancellationToken, ownsContainer: false));
                MediaTimestamp? start = await PositionVisualVideoAsync(video, options.Input.Request.Time, cancellationToken).ConfigureAwait(false);
                using VideoFrame? frame = start is MediaTimestamp target
                    ? await video.ReadFrameAtOrAfterAsync(target, cancellationToken).ConfigureAwait(false)
                    : await video.ReadFrameAsync(cancellationToken).ConfigureAwait(false);
                VisualExportResult result = await ExportVisualFrameAsync(frame, video.Stream.DisplayMatrix, false,
                    destination, encoder, container.Allocator, options, cancellationToken).ConfigureAwait(false);
                return result with { StreamIndex = video.Stream.StreamIndex };
            });
        }

        private static async Task<VisualExportResult> ExportVisualFrameAsync(VisualSession session, Stream destination,
            IImageEncoder encoder, MediaBufferAllocator allocator, VisualExportOptions options, CancellationToken cancellationToken)
        {
            using VideoFrame? frame = await session.ReadFrameAsync(cancellationToken).ConfigureAwait(false);
            bool preserveAspect = session.IsImage && (encoder.Features & ImageEncoderFeatures.SampleAspectRatio) != 0;
            VisualExportResult result = await ExportVisualFrameAsync(frame, session.DisplayMatrix, preserveAspect,
                destination, encoder, allocator, options, cancellationToken).ConfigureAwait(false);
            return result with { StreamIndex = session.StreamIndex };
        }

        private static Task<VisualExportResult> ExportVisualFrameAsync(VideoFrame? frame, VideoDisplayMatrix? displayMatrix,
            bool preserveAspect, Stream destination, IImageEncoder encoder, MediaBufferAllocator allocator,
            VisualExportOptions options, CancellationToken cancellationToken) =>
            ExportImageAsync(frame ?? throw new InvalidDataException("There is no frame at or after the requested timestamp."),
                destination, encoder, allocator,
                displayMatrix ?? throw new NotSupportedException("The video stream has no display transform interpretation."),
                preserveAspect, options, cancellationToken);

        /// <summary>Exports borrowed pixels through the same presentation policy as visual previews.</summary>
        public static async Task<VisualExportResult> ExportImageAsync(VideoFrame frame, Stream destination, IImageEncoder encoder,
            MediaBufferAllocator allocator, VideoDisplayMatrix displayMatrix, bool preserveSampleAspectRatio = false,
            VisualExportOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(frame);
            ArgumentNullException.ThrowIfNull(encoder);
            ValidateDestination(destination);
            options ??= new(); options.Validate();
            if (preserveSampleAspectRatio && (encoder.Features & ImageEncoderFeatures.SampleAspectRatio) == 0)
            { throw new NotSupportedException("The selected image encoder cannot preserve sample aspect ratio."); }
            using VideoFrame output = VisualFramePreparation.Apply(frame, displayMatrix, preserveSampleAspectRatio, options, allocator, cancellationToken,
                preserveBilevel: encoder.Features.HasFlag(ImageEncoderFeatures.Bilevel1));
            long bytes = await encoder.EncodeAsync(output, destination, allocator, cancellationToken).ConfigureAwait(false);
            return new(1, bytes, output.Format.Width, output.Format.Height, output.Timestamp, output.Duration);
        }

        /// <summary>Exports an image animation or video without decoding it twice. Frame durations are quantized cumulatively.
        /// Borrows source, destination, encoder and allocator. Reports each distinct warning once per operation.</summary>
        public async Task<VisualExportResult> ExportAnimationAsync(IByteSource source, Stream destination, IImageSequenceEncoder encoder,
            MediaBufferAllocator allocator, VisualExportOptions? options = null, Action<MediaOutputProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(encoder);
            ValidateDestination(destination);
            options ??= new(); options.Validate();
            HashSet<string> warnings = [];
            Action<string>? handler = options.WarningHandler;
            void Warn(string message) { if (warnings.Add(message)) { handler?.Invoke(message); } }
            options = options with { WarningHandler = Warn };
            VisualOpenOptions input = options.Input with
            {
                ReadImageSequence = true,
                Request = options.Input.Request with { WarningHandler = options.Input.Request.WarningHandler + Warn }
            };
            await using VisualSession session = await OpenVisualAsync(source, allocator, input, cancellationToken).ConfigureAwait(false);
            VideoFrameTimeQuantizer clock = new(encoder.DurationTimeBase);
            long count = 0, ticks = 0;
            int width = 0, height = 0;
            MediaTimestamp? first = null;
            using CountingWriteStream output = new(destination);
            long bytes = await encoder.EncodeAsync(PrepareAsync(cancellationToken), output, allocator, cancellationToken).ConfigureAwait(false);
            MediaDuration duration = new(ticks, encoder.DurationTimeBase);
            progress?.Invoke(new(duration, bytes, true, session.CodedDuration));
            return new(count, bytes, width, height, first, duration) { StreamIndex = session.StreamIndex };

            async IAsyncEnumerable<VideoFrame> PrepareAsync([EnumeratorCancellation] CancellationToken token)
            {
                while (await session.ReadFrameAsync(token).ConfigureAwait(false) is VideoFrame frame)
                {
                    using (frame)
                    using (VideoFrame pixels = VisualFramePreparation.Apply(frame, session.DisplayMatrix ?? throw new NotSupportedException("The video stream has no display transform interpretation."), false, options, allocator, token))
                    using (VideoFrame timed = clock.Apply(pixels))
                    {
                        if (count == 0) { first = timed.Timestamp; width = timed.Format.Width; height = timed.Format.Height; }
                        yield return timed;
                        count = checked(count + 1);
                        ticks = checked(ticks + timed.Duration!.Value.Value);
                        progress?.Invoke(new(new(ticks, encoder.DurationTimeBase), output.BytesWritten, false, session.CodedDuration));
                    }
                }
            }
        }

        private static void ValidateDestination(Stream destination)
        {
            ArgumentNullException.ThrowIfNull(destination);
            if (!destination.CanWrite) { throw new ArgumentException("The output destination must be writable.", nameof(destination)); }
        }
    }
}

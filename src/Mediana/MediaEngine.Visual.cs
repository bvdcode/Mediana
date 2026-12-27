// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.IO;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Recognizes registered image/document/animation or container video from content.
        /// Borrows the source and allocator; random-access input preserves its sequential cursor.
        /// Recognized decoder failures propagate without trying a different media interpretation.</summary>
        public async ValueTask<VisualSession> OpenVisualAsync(IByteSource source, MediaBufferAllocator allocator,
            VisualOpenOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new(); options.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            IImageDecoder? selected = options.Images.DecoderImplementationId is string id ? imageContext.GetDecoder(id) : null;
            int length = selected?.ProbeLength ?? Math.Max(ImageProbeLength, containers.Select(item => item.ProbeLength).DefaultIfEmpty().Max());
            if (selected is not null ? length > options.Images.MaxProbeBytes :
                length > options.Media.MaxProbeBytes || ImageProbeLength > options.Images.MaxProbeBytes)
            { throw new NotSupportedException("Registered visual recognition exceeds the configured probe byte limit."); }
            using WritableMediaBuffer writable = allocator.Allocate(length);
            int read = await MediaInputProbe.ReadAsync(source, writable.Memory, cancellationToken).ConfigureAwait(false);
            IImageDecoder? image = selected ?? FindImageDecoder(writable.Memory.Span[..read], source.Length ?? (read < length ? read : null));
            using MediaBuffer prefix = writable.Publish();
            IByteSource replay = MediaInputProbe.Replay(source, prefix, read);
            bool transferred = false;
            try
            {
                VisualSession session = image is not null
                    ? await OpenImageVisualAsync(replay, image, allocator, options, cancellationToken).ConfigureAwait(false)
                    : await OpenVideoVisualAsync(replay, allocator, options, cancellationToken).ConfigureAwait(false);
                transferred = image is null;
                return session;
            }
            finally
            {
                if (!transferred)
                {
                    await replay.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        private async ValueTask<VisualSession> OpenImageVisualAsync(IByteSource replay, IImageDecoder image,
            MediaBufferAllocator allocator, VisualOpenOptions options, CancellationToken cancellationToken)
        {
            if (options.StreamIndex is not null)
            {
                throw new NotSupportedException("Image, document and animation input does not select container streams.");
            }
            options.Request.Validate(image.Features);
            MediaBuffer encoded = await EncodedImageInput.ReadAsync(replay, options.Images.MaxInputBytes, allocator, cancellationToken).ConfigureAwait(false);
            return new ImageVisualSession(this, encoded, allocator, options);
        }

        private async ValueTask<VisualSession> OpenVideoVisualAsync(IByteSource replay, MediaBufferAllocator allocator,
            VisualOpenOptions options, CancellationToken cancellationToken)
        {
            ValidateVideoVisualRequest(options);
            VideoSession video = await OpenVideoAsync(replay, allocator, options.Media, options.StreamIndex, cancellationToken).ConfigureAwait(false);
            bool transferred = false;
            try
            {
                MediaTimestamp? target = await PositionVisualVideoAsync(video, options.Request.Time, cancellationToken).ConfigureAwait(false);
                VisualSession session = new VideoVisualSession(video, replay, target);
                transferred = true;
                return session;
            }
            finally
            {
                if (!transferred)
                {
                    await video.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        private static void ValidateVideoVisualRequest(VisualOpenOptions options)
        {
            if (options.Request.PageIndex != 0)
            {
                throw new NotSupportedException("Video input does not support document page selection.");
            }
        }

        private static async ValueTask<MediaTimestamp?> PositionVisualVideoAsync(VideoSession video,
            MediaTimestamp? time, CancellationToken cancellationToken)
        {
            MediaTimestamp? target = time;
            if (time is MediaTimestamp elapsed && video.Stream.PresentationOrigin is MediaTimestamp origin)
            {
                target = PlaybackClock.Add(origin, new MediaDuration(elapsed.Value, elapsed.TimeBase));
            }
            if (time is { Value: not 0 } && target is MediaTimestamp start && video.CanSeek)
            {
                await video.SeekAsync(start, cancellationToken).ConfigureAwait(false);
            }
            return target;
        }
    }
}

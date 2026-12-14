// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Starts background delivery from one sequential reader, using its original allocation budget.
        /// The session owns the reader on success. Failure leaves the reader with its caller.
        /// The cancellation token applies to opening. Dispose the session to stop reception.</summary>
        public LivePlaybackSession OpenLivePlayback(IContainerReader reader, MediaBufferAllocator allocator,
            LivePlaybackOptions? options = null, MediaOpenOptions? inputOptions = null, CancellationToken cancellationToken = default)
        {
            ContainerSession owner = AttachReader(reader, allocator, inputOptions, cancellationToken);
            return CreateLivePlayback(owner, options ?? new(), cancellationToken);
        }

        /// <summary>Starts live playback at the beginning of a container's sequential cursor.
        /// Ownership transfers on success. The caller retains ownership of any borrowed byte source.</summary>
        public LivePlaybackSession OpenLivePlayback(ContainerSession container, LivePlaybackOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(container);
            return container.Transfer(owner => CreateLivePlayback(owner, options ?? new(), cancellationToken));
        }

        private LivePlaybackSession CreateLivePlayback(ContainerSession owner, LivePlaybackOptions options, CancellationToken token)
        {
            options.Validate();
            token.ThrowIfCancellationRequested();
            EncodedStreamInfo? video = options.EnableVideo ? SelectPlaybackStream(owner, MediaKind.Video, options.VideoStreamIndex) : null;
            EncodedStreamInfo? audio = options.EnableAudio ? SelectPlaybackStream(owner, MediaKind.Audio, options.AudioStreamIndex) : null;
            if (video is null && audio is null)
            {
                throw new NotSupportedException("No enabled audio or video track is present.");
            }
            LivePlaybackTrack<VideoFrame>? pictures = null;
            LivePlaybackTrack<AudioFrame>? sound = null;
            try
            {
                if (video is not null) { pictures = OpenLiveTrack(owner, video, decoders, options); }
                if (audio is not null) { sound = OpenLiveTrack(owner, audio, audioDecoders, options); }
                token.ThrowIfCancellationRequested();
                return new(owner, pictures, sound);
            }
            catch (Exception error)
            {
                MediaResourceCleanup.DisposeAll(new IDisposable?[] { pictures, sound }.OfType<IDisposable>(), error);
                throw;
            }
        }

        private static LivePlaybackTrack<T> OpenLiveTrack<T>(ContainerSession owner, EncodedStreamInfo stream,
            IReadOnlyList<IDecoderFactory<T>> factories, LivePlaybackOptions options) where T : class, IDisposable
        {
            IDecoderFactory<T> factory = SelectDecoder(stream, factories);
            IMediaCodec<MediaPacket, T> decoder = factory.Create(stream, owner.Allocator);
            bool transferred = false;
            try
            {
                IRandomAccessInspector? inspector = null;
                if (stream.Kind == MediaKind.Video && options.MaxVideoLag.HasValue && decoder is not IIntraFrameVideoDecoder)
                {
                    if (stream.Format.Boundary != EncodedPacketBoundary.AccessUnit || factory is not IRandomAccessDecoderFactory access)
                    {
                        throw new NotSupportedException("Dropping late video requires independently verifiable access units.");
                    }
                    inspector = access.CreateRandomAccessInspector(stream);
                }
                LivePlaybackTrack<T> track = new(owner.Info, stream, decoder, inspector, options);
                transferred = true;
                return track;
            }
            finally
            {
                if (!transferred) { decoder.Dispose(); }
            }
        }
    }
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Execution;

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

        /// <summary>Opens a live source in the background. Reopens a fresh reader on transient input failures.
        /// Use the supplied allocator and honor cancellation during both open and packet reads.
        /// Dispose the returned session to cancel reception, including pending connection attempts.</summary>
        public LivePlaybackSession ConnectLivePlayback(LiveReaderFactory open, MediaBufferAllocator allocator,
            LivePlaybackOptions? options = null, LiveReconnectOptions? reconnect = null, MediaOpenOptions? inputOptions = null)
        {
            ArgumentNullException.ThrowIfNull(open);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new();
            options.Validate();
            reconnect ??= new();
            reconnect.Validate();
            inputOptions ??= new();
            inputOptions.Validate();
            MediaReadBudget budget = new(inputOptions.MaxPacketReads, inputOptions.MaxFrameReads);
            MediaOpenOptions perReader = inputOptions with { MaxPacketReads = null };
            LiveConnection connection = new(open, allocator, reconnect, options.TimeProvider,
                (reader, token) => CreateLiveRun(AttachReader(reader, allocator, perReader, token), options, token, reconnect));
            return new(allocator, budget, connection, options);
        }

        private LivePlaybackSession CreateLivePlayback(ContainerSession owner, LivePlaybackOptions options, CancellationToken token)
        {
            MediaReadBudget budget = new(maximumFrames: owner.Options.MaxFrameReads);
            return new(owner.Allocator, budget, CreateLiveRun(owner, options, token, null));
        }

        private LivePlaybackRun CreateLiveRun(ContainerSession owner, LivePlaybackOptions options, CancellationToken token,
            LiveReconnectOptions? reconnect)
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
                if (video is not null)
                {
                    pictures = OpenLiveTrack(owner, video, decoders, options, reconnect is not null);
                }
                if (audio is not null)
                {
                    bool direct = video is null && reconnect is null;
                    sound = OpenLiveTrack(owner, audio, audioDecoders, options, waitForRestart: false, direct);
                }
                token.ThrowIfCancellationRequested();
                return new(owner, pictures, sound, reconnect?.ReadTimeout);
            }
            catch (Exception error)
            {
                MediaResourceCleanup.DisposeAll(new IDisposable?[] { pictures, sound }.OfType<IDisposable>(), error);
                throw;
            }
        }

        private static LivePlaybackTrack<T> OpenLiveTrack<T>(ContainerSession owner, EncodedStreamInfo stream,
            IReadOnlyList<IDecoderFactory<T>> factories, LivePlaybackOptions options, bool waitForRestart,
            bool direct = false) where T : class, IDisposable
        {
            IDecoderFactory<T> factory = SelectDecoder(stream, factories);
            IMediaCodec<MediaPacket, T> decoder = factory.Create(stream, owner.Allocator);
            bool transferred = false;
            try
            {
                LiveVideoRecovery? recovery = LiveVideoRecovery.Create(stream, factory, decoder, options.MaxVideoLag.HasValue, waitForRestart);
                ILivePacketInput input = direct
                    ? new LiveDirectInput(owner, stream.StreamIndex)
                    : new LivePacketQueue(owner.Info, stream, decoder is IIntraFrameVideoDecoder, recovery, options);
                LivePlaybackTrack<T> track = new(input, stream, decoder, options.AudioBufferDuration);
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

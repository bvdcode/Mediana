// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Opens one container for application-clocked audio and video. Borrows the byte source.
        /// Simultaneous tracks require an indexed reader. A single track can be sequential.
        /// The buffer budget counts live rental capacity from the shared byte pool.</summary>
        public async ValueTask<PlaybackSession> OpenPlaybackAsync(IByteSource source, PlaybackOptions? options = null,
            MediaOpenOptions? inputOptions = null, CancellationToken cancellationToken = default)
        {
            options ??= new();
            options.Validate();
            inputOptions ??= new();
            inputOptions.Validate();
            MediaBufferAllocator allocator = new(inputOptions.BufferBudgetBytes, MemoryPool<byte>.Shared);
            await using ContainerSession container = await OpenContainerCoreAsync(source, allocator, inputOptions, cancellationToken).ConfigureAwait(false);
            return OpenPlayback(container, options, cancellationToken);
        }

        /// <summary>Transfers the unopened packet cursors and allocation budget to a playback session.
        /// No headers or indices are read again. Failure leaves the container with its caller.</summary>
        public PlaybackSession OpenPlayback(ContainerSession container, PlaybackOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(container);
            options ??= new();
            options.Validate();
            return container.Transfer(owner => CreatePlayback(owner, options, cancellationToken));
        }

        private PlaybackSession CreatePlayback(ContainerSession owner, PlaybackOptions options, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EncodedStreamInfo? video = options.EnableVideo ? SelectPlaybackStream(owner, MediaKind.Video, options.VideoStreamIndex) : null;
            EncodedStreamInfo? audio = options.EnableAudio ? SelectPlaybackStream(owner, MediaKind.Audio, options.AudioStreamIndex) : null;
            if (video is null && audio is null)
            {
                throw new NotSupportedException("No enabled audio or video track is present.");
            }
            if (options.RightAudioStreamIndex.HasValue && audio is null)
            {
                throw new ArgumentException("Stereo playback requires two audio tracks.", nameof(options));
            }
            if (audio is not null && (video is not null || options.RightAudioStreamIndex.HasValue) && !owner.CanReadPacketsAt)
            {
                throw new NotSupportedException("Synchronized playback requires independent indexed track cursors.");
            }
            MediaReadBudget budget = new(owner.Options.MaxPacketReads, owner.Options.MaxFrameReads);
            PlaybackVideoTrack? pictures = null;
            IPlaybackAudio? sound = null;
            try
            {
                if (video is not null)
                {
                    pictures = OpenPlaybackVideo(owner, video, budget, token);
                }
                if (audio is not null)
                {
                    sound = OpenPlaybackAudio(owner, audio, options.RightAudioStreamIndex, budget, token);
                }
                PlaybackSession session = new(this, owner, budget, pictures, sound, options);
                if (options.Loop && !session.CanSeek)
                {
                    throw new NotSupportedException("Looping requires seekable playback tracks.");
                }
                token.ThrowIfCancellationRequested();
                return session;
            }
            catch (Exception error)
            {
                MediaResourceCleanup.DisposeAll(new IDisposable?[] { pictures, sound }.OfType<IDisposable>(), error);
                throw;
            }
        }

        internal PlaybackVideoTrack OpenPlaybackVideo(ContainerSession owner, EncodedStreamInfo stream,
            MediaReadBudget budget, CancellationToken token)
        {
            MediaTimeRange? range = owner.GetPresentationRange(stream.StreamIndex, token);
            MediaDecodePipeline<VideoFrame> pipeline = CreateTrackDecoder(stream, decoders, owner.Reader, owner.Allocator, budget);
            return new(stream, range, DecodedFrameReader<VideoFrame>.Create(pipeline, budget,
                owner.Options.AlignVideoToFirstFrame ? range : null));
        }

        internal IPlaybackAudio OpenPlaybackAudio(ContainerSession owner, EncodedStreamInfo stream, int? rightIndex,
            MediaReadBudget budget, CancellationToken token)
        {
            if (rightIndex is null)
            {
                return OpenAudioTrack(owner, stream, budget, token);
            }
            if (rightIndex == stream.StreamIndex)
            {
                throw new ArgumentException("Stereo playback requires distinct audio streams.", nameof(rightIndex));
            }
            EncodedStreamInfo right = SelectPlaybackStream(owner, MediaKind.Audio, rightIndex)!;
            PlaybackAudioTrack left = OpenAudioTrack(owner, stream, budget, token);
            PlaybackAudioTrack? other = null;
            try
            {
                other = OpenAudioTrack(owner, right, budget, token);
                return new StereoPlaybackTrack(left, other, owner.Allocator);
            }
            catch (Exception error)
            {
                MediaResourceCleanup.DisposeAll(new IDisposable?[] { left, other }.OfType<IDisposable>(), error);
                throw;
            }
        }

        private PlaybackAudioTrack OpenAudioTrack(ContainerSession owner, EncodedStreamInfo stream,
            MediaReadBudget budget, CancellationToken token)
        {
            MediaTimeRange? range = owner.GetPresentationRange(stream.StreamIndex, token);
            return new(stream, range, budget, CreateTrackDecoder(stream, audioDecoders, owner.Reader, owner.Allocator, budget), owner.Allocator);
        }

        internal static EncodedStreamInfo? SelectPlaybackStream(ContainerSession container, MediaKind kind, int? index)
        {
            if (index is null)
            {
                return container.Streams.FirstOrDefault(stream => stream.Kind == kind);
            }
            return container.Streams.SingleOrDefault(stream => stream.StreamIndex == index && stream.Kind == kind)
                ?? throw new ArgumentException($"Stream {index} is missing or is not a {kind} track.", nameof(index));
        }
    }
}

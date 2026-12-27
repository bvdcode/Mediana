// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;
using Mediana.Processing;

namespace Mediana.Streaming.Hls
{
    /// <summary>Plans one video rendition and optional audio using indexed clocks and codec restart inspection.
    /// The plan borrows the reader and allocator. Keep the source immutable and do not overlap reader operations.</summary>
    public static class HlsVodPlanner
    {
        /// <summary>Borrow the session's index and allocator. Each write re-enters the session without moving its cursor.</summary>
        public static Task<HlsVodPlan> CreateAsync(ContainerSession container, HlsVodOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(container);
            return container.UseIndexedReaderAsync(reader =>
            {
                if (reader is not IIndexedPacketTimingReader timing)
                {
                    throw new NotSupportedException("VOD planning requires indexed packet timing.");
                }
                return CreateCoreAsync(timing, container.Allocator, options ?? new() { Input = container.Options },
                    container, cancellationToken).AsTask();
            });
        }

        public static ValueTask<HlsVodPlan> CreateAsync(IIndexedPacketTimingReader reader, MediaBufferAllocator allocator,
            HlsVodOptions? options = null, CancellationToken cancellationToken = default) =>
            CreateCoreAsync(reader, allocator, options, null, cancellationToken);

        /// <summary>Plan AVC copy from sparse container cues. Codec restart and byte limits are
        /// verified when the corresponding window is requested, before writing to its destination.</summary>
        public static HlsDeferredVodPlan CreateDeferred(IContainerCueIndex index, MediaBufferAllocator allocator,
            HlsVodOptions? options = null, CancellationToken cancellationToken = default)
        {
            options = ValidateDeferred(index, allocator, options, cancellationToken);
            if (HlsTrackPlanner.NeedsAudioPreparation(index.Streams, allocator, options, true))
            {
                throw new ArgumentException("Use CreateDeferredAsync to probe the selected audio decoder.", nameof(options));
            }
            return new(index, allocator, options, cancellationToken);
        }

        /// <summary>Plan AVC copy, resolving the selected audio decoder only if AAC conversion is needed.</summary>
        public static async ValueTask<HlsDeferredVodPlan> CreateDeferredAsync(IContainerCueIndex index, MediaBufferAllocator allocator,
            HlsVodOptions? options = null, CancellationToken cancellationToken = default)
        {
            options = ValidateDeferred(index, allocator, options, cancellationToken);
            if (HlsTrackPlanner.NeedsAudioPreparation(index.Streams, allocator, options, true))
            {
                HlsAacEncoding encoding = await HlsAudioProbe.PrepareAsync(index, allocator, options, cancellationToken)
                    .ConfigureAwait(false);
                options = HlsTrackPlanner.PreparedAudio(options, encoding);
            }
            return new(index, allocator, options, cancellationToken);
        }

        private static HlsVodOptions ValidateDeferred(IContainerCueIndex index, MediaBufferAllocator allocator,
            HlsVodOptions? options, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(index);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new() { VideoStreamIndex = index.VideoStreamIndex };
            cancellationToken.ThrowIfCancellationRequested();
            options.Validate();
            if (options.VideoStreamIndex != index.VideoStreamIndex || options.VideoMode == HlsTrackMode.Encode || options.AvcPreparation is not null)
            {
                throw new ArgumentException("Deferred copy requires the indexed video stream.", nameof(options));
            }
            HlsTrackCompatibility compatibility = new(allocator, options);
            if (compatibility.Video(index.Streams.Single(s => s.StreamIndex == index.VideoStreamIndex)) is string reason)
            {
                throw new CueIndexUnavailableException(reason);
            }
            return options with { VideoMode = HlsTrackMode.Copy };
        }

        internal static ValueTask<HlsVodPlan> ResolveAsync(HlsCueSelection selection, MediaBufferAllocator allocator,
            HlsVodOptions options, CancellationToken token, bool inspectSize) =>
            CreateCoreAsync(selection.Packets.Reader, allocator, options, null, token, cue: selection, inspectSize: inspectSize);

        private static async ValueTask<HlsVodPlan> CreateCoreAsync(IIndexedPacketTimingReader reader,
            MediaBufferAllocator allocator, HlsVodOptions? options, ContainerSession? container, CancellationToken cancellationToken,
            HlsCueSelection? cue = null, bool inspectSize = false)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new();
            options.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            (EncodedStreamInfo video, EncodedStreamInfo? audio, options) = await PrepareTracksAsync(reader, allocator, options,
                cancellationToken).ConfigureAwait(false);
            HlsTrackCompatibility compatibility = new(allocator, options);
            string? videoReason = compatibility.Video(video);
            (HlsVodPlan? copy, videoReason) = await TryCreateCopyPlanAsync(reader, allocator, options, container,
                video, audio, videoReason, cue, inspectSize, cancellationToken).ConfigureAwait(false);
            if (copy is not null)
            {
                return copy;
            }
            return await BuildEncodedPlanAsync(reader, allocator, options, container, video, audio, videoReason, cue,
                cancellationToken).ConfigureAwait(false);
        }

        private static async ValueTask<(EncodedStreamInfo Video, EncodedStreamInfo? Audio, HlsVodOptions Options)> PrepareTracksAsync(
            IIndexedPacketTimingReader reader, MediaBufferAllocator allocator, HlsVodOptions options,
            CancellationToken cancellationToken)
        {
            EncodedStreamInfo video = HlsTrackPlanner.SelectVideo(reader.Streams, options.VideoStreamIndex);
            if (HlsTrackPlanner.NeedsAudioPreparation(reader.Streams, allocator, options, false))
            {
                HlsAacEncoding encoding = await HlsAudioProbe.PrepareAsync(reader, reader, allocator, options, cancellationToken)
                    .ConfigureAwait(false);
                options = HlsTrackPlanner.PreparedAudio(options, encoding);
            }
            EncodedStreamInfo? audio = HlsTrackPlanner.SelectAudio(reader.Streams, options);
            if (options.AvcPreparation is HlsAvcPreparation preparation &&
                (preparation.Preparation.MaximumWidth.HasValue || preparation.Preparation.MaximumHeight.HasValue))
            {
                options = await preparation.PrepareAsync(reader, video, allocator, options, cancellationToken).ConfigureAwait(false);
            }
            return (video, audio, options);
        }

        private static async ValueTask<HlsVodPlan> BuildEncodedPlanAsync(IIndexedPacketTimingReader reader,
            MediaBufferAllocator allocator, HlsVodOptions options, ContainerSession? container, EncodedStreamInfo video,
            EncodedStreamInfo? audio, string? videoReason, HlsCueSelection? cue, CancellationToken cancellationToken)
        {
            if (options.AvcPreparation is HlsAvcPreparation encodingPreparation)
            {
                options = await encodingPreparation.PrepareAsync(reader, video, allocator, options, cancellationToken).ConfigureAwait(false);
            }
            HlsVodPlan encoded = await BuildRenditionAsync(reader, allocator, options, container, video, audio,
                null, videoReason, cue, cancellationToken).ConfigureAwait(false);
            if (HlsVodRestrictions.FindViolation(encoded, options) is string restriction)
            {
                throw new NotSupportedException(restriction);
            }
            return encoded;
        }

        private static async ValueTask<(HlsVodPlan? Plan, string? Reason)> TryCreateCopyPlanAsync(
            IIndexedPacketTimingReader reader, MediaBufferAllocator allocator, HlsVodOptions options,
            ContainerSession? container, EncodedStreamInfo video, EncodedStreamInfo? audio, string? videoReason,
            HlsCueSelection? cue, bool inspectSize, CancellationToken cancellationToken)
        {
            if (!HlsTrackPlanner.ShouldCopy(options.VideoMode, videoReason))
            {
                return (null, videoReason);
            }

            HlsPlanningOptions planning = options.Planning;
            while (true)
            {
                try
                {
                    (HlsVodPlan copy, Mp4AvcSegment[] copies, string? restriction) = await CreateCopyAttemptAsync(
                        reader, allocator, options, container, video, audio, planning, cue, inspectSize,
                        cancellationToken).ConfigureAwait(false);
                    videoReason = restriction;
                    if (restriction is null)
                    {
                        return (copy, null);
                    }
                    if (!CanRetryCopyPlan(reader, video, options, planning, copies, cue, cancellationToken))
                    {
                        break;
                    }
                    HlsPlanningOptions retry = options.Planning with { TargetDuration = new(1, video.TimeBase) };
                    if (retry == options.Planning)
                    {
                        break;
                    }
                    planning = retry;
                }
                catch (NotSupportedException error) when (MediaReadErrors.Classify(error) == MediaReadErrorKind.Unsupported &&
                    options.VideoMode == HlsTrackMode.Automatic &&
                    (options.VideoEncoding is not null || options.AvcPreparation is not null))
                {
                    return (null, error.Message);
                }
            }

            if (options.VideoMode == HlsTrackMode.Copy)
            {
                throw new NotSupportedException(videoReason);
            }
            return (null, videoReason);
        }

        private static async ValueTask<(HlsVodPlan Plan, Mp4AvcSegment[] Copies, string? Restriction)> CreateCopyAttemptAsync(
            IIndexedPacketTimingReader reader, MediaBufferAllocator allocator, HlsVodOptions options,
            ContainerSession? container, EncodedStreamInfo video, EncodedStreamInfo? audio, HlsPlanningOptions planning,
            HlsCueSelection? cue, bool inspectSize, CancellationToken cancellationToken)
        {
            Mp4AvcSegment[] copies = await AvcSegmentPlanner.CreateAsync(reader, video, planning, true, allocator,
                cancellationToken, cue).ConfigureAwait(false);
            HlsVodPlan copy = await BuildRenditionAsync(reader, allocator, options, container, video, audio,
                copies, null, cue, cancellationToken).ConfigureAwait(false);
            string? restriction = HlsVodRestrictions.FindViolation(copy, options, inspectSize);
            return (copy, copies, restriction);
        }

        private static bool CanRetryCopyPlan(IIndexedPacketTimingReader reader, EncodedStreamInfo video,
            HlsVodOptions options, HlsPlanningOptions planning, Mp4AvcSegment[] copies, HlsCueSelection? cue,
            CancellationToken cancellationToken) => cue is null && planning == options.Planning &&
                HasInnerKeyFrame(reader, video.StreamIndex, copies, cancellationToken);

        private static async ValueTask<HlsVodPlan> BuildRenditionAsync(IIndexedPacketTimingReader reader,
            MediaBufferAllocator allocator, HlsVodOptions options, ContainerSession? container, EncodedStreamInfo video,
            EncodedStreamInfo? audio, Mp4AvcSegment[]? copies, string? videoReason, HlsCueSelection? cue,
            CancellationToken cancellationToken)
        {
            MediaEngineBuilder engine = new();
            (HlsVideoWindow[] windows, EncodedStreamInfo outputVideo, options) = PrepareVideo(
                reader, allocator, options, video, copies, videoReason, cue, engine, cancellationToken);
            (HlsEncodedAudioTrack? encodedAudio, EncodedStreamInfo? outputAudio, string? audioReason) = ConfigureAudio(
                reader, allocator, options, audio, windows, cue, engine);
            HlsVodSegment[] segments = await HlsVodIndex.BuildAsync(reader, allocator, options, windows, copies,
                encodedAudio is null ? audio : null, encodedAudio, cancellationToken, cue).ConfigureAwait(false);
            return new(reader, allocator, engine.Build(), options, segments, outputVideo, outputAudio, encodedAudio,
                videoReason, audioReason, container);
        }

        private static (HlsVideoWindow[] Windows, EncodedStreamInfo OutputVideo, HlsVodOptions Options) PrepareVideo(
            IIndexedPacketTimingReader reader, MediaBufferAllocator allocator, HlsVodOptions options,
            EncodedStreamInfo video, Mp4AvcSegment[]? copies, string? videoReason, HlsCueSelection? cue,
            MediaEngineBuilder engine, CancellationToken cancellationToken)
        {
            (HlsVideoWindow[] windows, EncodedStreamInfo outputVideo, HlsVodOptions preparedOptions) = HlsVideoPreparation.Prepare(
                reader, allocator, options, video, copies, videoReason, cue, engine, cancellationToken);
            if (copies is null)
            {
                RequireTransport(outputVideo, allocator, preparedOptions);
            }
            return (windows, outputVideo, preparedOptions);
        }

        private static (HlsEncodedAudioTrack? Encoded, EncodedStreamInfo? Output, string? Reason) ConfigureAudio(
            IIndexedPacketTimingReader reader, MediaBufferAllocator allocator, HlsVodOptions options,
            EncodedStreamInfo? audio, HlsVideoWindow[] windows, HlsCueSelection? cue, MediaEngineBuilder engine)
        {
            HlsEncodedAudioTrack? encodedAudio = null;
            EncodedStreamInfo? outputAudio = audio;
            HlsAacEncoding? encoding = HlsTrackPlanner.ResolveAudio(audio, allocator, options, out string? audioReason);
            if (encoding is null)
            {
                return (null, outputAudio, audioReason);
            }
            engine.AddAudioDecoder(encoding.Decoder);
            encodedAudio = new(reader, encoding, cue?.Presentation ?? new(windows[0].Start, windows[^1].End), allocator, 1, 2);
            outputAudio = encodedAudio.Definition.Stream;
            RequireTransport(outputAudio, allocator, options);
            return (encodedAudio, outputAudio, audioReason);
        }

        private static bool HasInnerKeyFrame(IIndexedPacketTimingReader reader, int stream, Mp4AvcSegment[] groups,
            CancellationToken token)
        {
            foreach (Mp4AvcSegment group in groups)
            {
                for (int i = 1; i < group.SampleCount; i++)
                {
                    if (reader.GetPacketTiming(stream, group.FirstSample + i, token).IsKeyFrame == true) { return true; }
                }
            }
            return false;
        }

        private static void RequireTransport(EncodedStreamInfo output, MediaBufferAllocator allocator, HlsVodOptions options)
        {
            if (MpegTsWriter.GetUnsupportedReason(output, allocator, options.Transport) is string reason)
            {
                throw new NotSupportedException(reason);
            }
        }

    }
}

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
using Mediana.Formats.Audio;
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
            if (NeedsPreparation(index.Streams, allocator, options, true))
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
            if (NeedsPreparation(index.Streams, allocator, options, true))
            {
                HlsAacEncoding encoding = await HlsAudioProbe.PrepareAsync(index, allocator, options, cancellationToken)
                    .ConfigureAwait(false);
                options = Prepared(options, encoding);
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
            if (VideoRestriction(index.Streams.Single(s => s.StreamIndex == index.VideoStreamIndex), allocator, options) is string reason)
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
            EncodedStreamInfo video = Select(reader.Streams, options.VideoStreamIndex, MediaKind.Video);
            if (NeedsPreparation(reader.Streams, allocator, options, false))
            {
                HlsAacEncoding encoding = await HlsAudioProbe.PrepareAsync(reader, reader, allocator, options, cancellationToken)
                    .ConfigureAwait(false);
                options = Prepared(options, encoding);
            }
            EncodedStreamInfo? audio = SelectAudio(reader.Streams, options);
            if (options.AvcPreparation is HlsAvcPreparation preparation &&
                (preparation.Preparation.MaximumWidth.HasValue || preparation.Preparation.MaximumHeight.HasValue))
            {
                options = await preparation.PrepareAsync(reader, video, allocator, options, cancellationToken).ConfigureAwait(false);
            }
            string? videoReason = VideoRestriction(video, allocator, options);
            (HlsVodPlan? copy, videoReason) = await TryCreateCopyPlanAsync(reader, allocator, options, container,
                video, audio, videoReason, cue, inspectSize, cancellationToken).ConfigureAwait(false);
            if (copy is not null)
            {
                return copy;
            }
            if (options.AvcPreparation is HlsAvcPreparation encodingPreparation)
            {
                options = await encodingPreparation.PrepareAsync(reader, video, allocator, options, cancellationToken).ConfigureAwait(false);
            }
            HlsVodPlan encoded = await BuildRenditionAsync(reader, allocator, options, container, video, audio,
                null, videoReason, cue, cancellationToken).ConfigureAwait(false);
            if (SegmentRestriction(encoded, options) is string restriction)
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
            if (!ShouldCopy(options.VideoMode, videoReason))
            {
                return (null, videoReason);
            }

            HlsPlanningOptions planning = options.Planning;
            while (true)
            {
                Mp4AvcSegment[] copies;
                try
                {
                    copies = await AvcSegmentPlanner.CreateAsync(reader, video, planning, true, allocator,
                        cancellationToken, cue).ConfigureAwait(false);
                }
                catch (NotSupportedException error) when (MediaReadErrors.Classify(error) == MediaReadErrorKind.Unsupported &&
                    options.VideoMode == HlsTrackMode.Automatic &&
                    (options.VideoEncoding is not null || options.AvcPreparation is not null))
                {
                    return (null, error.Message);
                }

                HlsVodPlan copy = await BuildRenditionAsync(reader, allocator, options, container, video, audio,
                    copies, null, cue, cancellationToken).ConfigureAwait(false);
                videoReason = SegmentRestriction(copy, options, inspectSize);
                if (videoReason is null)
                {
                    return (copy, null);
                }
                if (cue is not null || planning != options.Planning ||
                    !HasInnerKeyFrame(reader, video.StreamIndex, copies, cancellationToken))
                {
                    break;
                }
                planning = options.Planning with { TargetDuration = new(1, video.TimeBase) };
                if (planning == options.Planning)
                {
                    break;
                }
            }

            if (options.VideoMode == HlsTrackMode.Copy)
            {
                throw new NotSupportedException(videoReason);
            }
            return (null, videoReason);
        }

        private static async ValueTask<HlsVodPlan> BuildRenditionAsync(IIndexedPacketTimingReader reader,
            MediaBufferAllocator allocator, HlsVodOptions options, ContainerSession? container, EncodedStreamInfo video,
            EncodedStreamInfo? audio, Mp4AvcSegment[]? copies, string? videoReason, HlsCueSelection? cue,
            CancellationToken cancellationToken)
        {
            MediaEngineBuilder engine = new();
            (HlsVideoWindow[] windows, EncodedStreamInfo outputVideo, HlsVodOptions preparedOptions) = PrepareVideo(
                reader, allocator, options, video, copies, videoReason, cue, engine, cancellationToken);
            options = preparedOptions;

            HlsEncodedAudioTrack? encodedAudio = null;
            EncodedStreamInfo? outputAudio = audio;
            HlsAacEncoding? encoding = ResolveAudio(audio, allocator, options, out string? audioReason);
            if (encoding is not null)
            {
                engine.AddAudioDecoder(encoding.Decoder);
                encodedAudio = new(reader, encoding, cue?.Presentation ?? new(windows[0].Start, windows[^1].End), allocator, 1, 2);
                outputAudio = encodedAudio.Definition.Stream;
                RequireTransport(outputAudio, allocator, options);
            }
            HlsVodSegment[] segments = await HlsVodIndex.BuildAsync(reader, allocator, options, windows, copies,
                encodedAudio is null ? audio : null, encodedAudio, cancellationToken, cue).ConfigureAwait(false);
            return new(reader, allocator, engine.Build(), options, segments, outputVideo, outputAudio, encodedAudio,
                videoReason, audioReason, container);
        }

        private static (HlsVideoWindow[] Windows, EncodedStreamInfo Output, HlsVodOptions Options) PrepareVideo(
            IIndexedPacketTimingReader reader, MediaBufferAllocator allocator, HlsVodOptions options,
            EncodedStreamInfo video, Mp4AvcSegment[]? copies, string? videoReason, HlsCueSelection? cue,
            MediaEngineBuilder engine, CancellationToken cancellationToken)
        {
            if (copies is not null)
            {
                HlsVideoWindow[] copyWindows = cue is null
                    ? copies.Select(item => new HlsVideoWindow(item.Number, item.PresentationStart, item.Duration)).ToArray()
                    : [cue.Window];
                return (copyWindows, video, options);
            }

            HlsAvcEncoding settings = options.VideoEncoding ?? throw new NotSupportedException(
                $"Supply video encoding settings. {videoReason}");
            if (settings.Decoder.GetUnsupportedReason(video) is string reason)
            {
                throw new NotSupportedException(reason);
            }
            if (settings.Decoder is not IRandomAccessDecoderFactory)
            {
                throw new NotSupportedException("On-demand video encoding requires decoder restart inspection.");
            }
            engine.AddVideoDecoder(settings.Decoder);
            using VideoSegmentPlan intervals = VideoSegmentPlanner.Create(reader, video.StreamIndex,
                options.Planning.TargetDuration, options.MaximumSegmentDuration, allocator, cancellationToken);
            if (intervals.Count > options.Planning.MaximumSegments)
            {
                throw new NotSupportedException("The video segment count exceeds the configured limit.");
            }

            HlsVideoWindow[] windows = intervals
                .Select((range, number) => new HlsVideoWindow(number, range.Start, range.Duration)).ToArray();
            VideoDisplayMatrix matrix = video.DisplayMatrix ??
                throw new NotSupportedException("Video encoding requires a declared display transform.");
            if (options.BrowserCompatible)
            {
                settings = HlsBrowserProfile.Fit(settings, matrix, intervals.PeakFrameRate, allocator);
                options = options with { VideoEncoding = settings };
            }
            using VideoPreparation prepared = new(settings.InputFormat, matrix, allocator, settings.Preparation);
            using H264Encoder encoder = H264Encoder.Create(prepared.OutputFormat, windows[0].Start.TimeBase, allocator, settings.Encoder);
            EncodedStreamInfo output = encoder.Stream;
            RequireTransport(output, allocator, options);
            return (windows, output, options);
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

        private static string? SegmentRestriction(HlsVodPlan plan, HlsVodOptions options, bool inspectSize = false)
        {
            if (options.MaximumSegmentDuration is null && options.Transport.MaximumOutputBytes is null) { return null; }
            foreach (HlsVodSegment segment in plan.Segments)
            {
                if (ExceedsMaximumDuration(segment, options.MaximumSegmentDuration))
                {
                    return $"Segment {segment.Number} exceeds the maximum segment duration.";
                }
                if (ExceedsMaximumBytes(plan, segment, options, inspectSize))
                {
                    return $"Stream copy cannot guarantee the MPEG-TS byte limit for segment {segment.Number}.";
                }
            }
            return null;
        }

        private static bool ExceedsMaximumDuration(HlsVodSegment segment, MediaDuration? maximum)
        {
            if (maximum is not MediaDuration limit)
            {
                return false;
            }
            MediaTimestamp boundary = new(limit.Value, limit.TimeBase);
            MediaTimestamp segmentDuration = new(segment.Duration.Value, segment.Duration.TimeBase);
            MediaTimestamp videoDuration = new(segment.Video.Duration.Value, segment.Video.Duration.TimeBase);
            return segmentDuration.CompareTo(boundary) > 0 || videoDuration.CompareTo(boundary) > 0;
        }

        private static bool ExceedsMaximumBytes(HlsVodPlan plan, HlsVodSegment segment, HlsVodOptions options,
            bool inspectSize)
        {
            return !inspectSize && plan.CopiesVideo && options.Transport.MaximumOutputBytes is long bytes &&
                !segment.Size.GuaranteesFit(bytes);
        }

        private static void RequireTransport(EncodedStreamInfo output, MediaBufferAllocator allocator, HlsVodOptions options)
        {
            if (MpegTsWriter.GetUnsupportedReason(output, allocator, options.Transport) is string reason)
            {
                throw new NotSupportedException(reason);
            }
        }

        private static string? VideoRestriction(EncodedStreamInfo video, MediaBufferAllocator allocator, HlsVodOptions options)
        {
            if (video.DisplayMatrix is VideoDisplayMatrix matrix && matrix != VideoDisplayMatrix.Identity)
            {
                return "MPEG-TS copy cannot apply the video display transform.";
            }
            if (options.BrowserCompatible && !HlsBrowserProfile.CanCopyVideo(video))
            {
                return "The video requires conversion to the browser AVC profile.";
            }
            VideoPreparationOptions? settings = options.VideoEncoding?.Preparation ?? options.AvcPreparation?.Preparation;
            VideoFormat? format = options.VideoEncoding?.InputFormat ?? video.VideoFormat;
            if (settings?.SourceColorInterpretation is not null)
            {
                return "The requested color interpretation requires encoding.";
            }
            if (RequiresVideoPreparation(settings, format))
            {
                return "The requested video preparation requires encoding.";
            }
            return MpegTsWriter.GetUnsupportedReason(video, allocator, options.Transport);
        }

        private static bool RequiresVideoPreparation(VideoPreparationOptions? settings, VideoFormat? format)
        {
            if (settings is null || format is null)
            {
                return false;
            }
            if (!settings.FitsDimensions(format, VideoDisplayMatrix.Identity))
            {
                return true;
            }
            if (settings.FitEvenDimensions && ((format.Width | format.Height) & 1) != 0)
            {
                return true;
            }
            if (settings.InterlacedField.HasValue && format.ScanMode != VideoScanMode.Progressive)
            {
                return true;
            }
            return settings.OutputPixelFormat is VideoPixelFormat pixel && pixel != format.PixelFormat;
        }

        private static bool NeedsPreparation(IReadOnlyList<EncodedStreamInfo> streams, MediaBufferAllocator allocator,
            HlsVodOptions options, bool declarationsOnly) =>
            options.AacPreparation is not null && !ShouldCopy(options.AudioMode,
                AudioRestriction(SelectAudio(streams, options)!, allocator, options, declarationsOnly));

        private static HlsVodOptions Prepared(HlsVodOptions options, HlsAacEncoding encoding) =>
            options with { AacPreparation = null, AudioEncoding = encoding, RequireAac = true };

        private static string? AudioRestriction(EncodedStreamInfo audio, MediaBufferAllocator allocator, HlsVodOptions options,
            bool declarationsOnly)
        {
            if (options.BrowserCompatible && !HlsBrowserProfile.CanCopyAudio(audio))
            {
                return "The browser profile requires mono or stereo AAC-LC.";
            }
            if ((options.RequireAac || options.AacPreparation is { PreserveCompatibleAudio: false }) && audio.CodecId != AacConfiguration.CodecId)
            {
                return "The rendition requires AAC.";
            }
            if (RequiresAudioPreparation(options.AudioEncoding))
            {
                return "The requested audio preparation requires encoding.";
            }
            if (declarationsOnly && audio.Configuration.IsEmpty &&
                audio.CodecId is AacConfiguration.CodecId or Mp2FrameHeader.CodecId or Mp3FrameHeader.CodecId)
            {
                return null;
            }
            return MpegTsWriter.GetUnsupportedReason(audio, allocator, options.Transport);
        }

        private static bool RequiresAudioPreparation(HlsAacEncoding? settings)
        {
            if (settings is null)
            {
                return false;
            }
            if (settings.FillGapsWithSilence)
            {
                return true;
            }
            return settings.Channels is int channels && channels != settings.InputFormat.Channels.Count;
        }

        internal static EncodedStreamInfo? SelectAudio(IReadOnlyList<EncodedStreamInfo> streams, HlsVodOptions options)
        {
            int? audioIndex = options.AudioStreamIndex ?? options.AudioEncoding?.SourceStreamIndex;
            if (audioIndex is int index) { return Select(streams, index, MediaKind.Audio); }
            if (options.AudioMode != HlsTrackMode.Automatic)
            {
                throw new ArgumentException("Select an audio stream before requesting an audio operation.", nameof(options));
            }
            return null;
        }

        internal static HlsAacEncoding? ResolveAudio(EncodedStreamInfo? audio, MediaBufferAllocator allocator,
            HlsVodOptions options, out string? reason, bool declarationsOnly = false)
        {
            reason = audio is null ? null : AudioRestriction(audio, allocator, options, declarationsOnly);
            if (audio is null || ShouldCopy(options.AudioMode, reason)) { return null; }
            return options.AudioEncoding ?? throw new NotSupportedException($"Supply audio encoding settings. {reason}");
        }

        private static EncodedStreamInfo Select(IReadOnlyList<EncodedStreamInfo> streams, int index, MediaKind kind) =>
            streams.SingleOrDefault(item => item.StreamIndex == index && item.Kind == kind)
                ?? throw new ArgumentException($"There is no {kind} track at stream index {index}.", nameof(index));

        private static bool ShouldCopy(HlsTrackMode mode, string? unsupported) => mode switch
        {
            HlsTrackMode.Automatic => unsupported is null,
            HlsTrackMode.Copy when unsupported is null => true,
            HlsTrackMode.Copy => throw new NotSupportedException(unsupported),
            HlsTrackMode.Encode => false,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }
}

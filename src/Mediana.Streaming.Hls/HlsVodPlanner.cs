// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Execution;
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

        private static async ValueTask<HlsVodPlan> CreateCoreAsync(IIndexedPacketTimingReader reader,
            MediaBufferAllocator allocator, HlsVodOptions? options, ContainerSession? container, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new();
            ArgumentNullException.ThrowIfNull(options.Planning);
            ArgumentNullException.ThrowIfNull(options.Transport);
            ArgumentNullException.ThrowIfNull(options.Input);
            options.Planning.Validate();
            options.Input.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            EncodedStreamInfo video = Select(reader, options.VideoStreamIndex, MediaKind.Video);
            int? audioIndex = options.AudioStreamIndex ?? options.AudioEncoding?.SourceStreamIndex;
            if (options.AudioEncoding is not null && audioIndex != options.AudioEncoding.SourceStreamIndex)
            {
                throw new ArgumentException("The AAC decoder must address the selected audio stream.", nameof(options));
            }
            EncodedStreamInfo? audio = audioIndex is int index ? Select(reader, index, MediaKind.Audio) : null;
            string? videoReason = VideoRestriction(video, allocator, options);
            Mp4AvcSegment[]? copies = null;
            if (ShouldCopy(options.VideoMode, videoReason))
            {
                try
                {
                    copies = await AvcSegmentPlanner.CreateAsync(reader, video, options.Planning, true, allocator, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (NotSupportedException error) when (options.VideoMode == HlsTrackMode.Automatic && options.VideoEncoding is not null)
                {
                    videoReason = error.Message;
                }
            }
            MediaEngineBuilder engine = new();
            HlsVideoWindow[] windows;
            EncodedStreamInfo outputVideo;
            if (copies is not null)
            {
                windows = copies.Select(item => new HlsVideoWindow(item.Number, item.PresentationStart, item.Duration)).ToArray();
                outputVideo = video;
            }
            else
            {
                HlsAvcEncoding settings = options.VideoEncoding ?? throw new NotSupportedException(
                    $"Supply video encoding settings. {videoReason}");
                if (settings.Decoder.GetUnsupportedReason(video) is string reason) { throw new NotSupportedException(reason); }
                if (settings.Decoder is not IRandomAccessDecoderFactory)
                {
                    throw new NotSupportedException("On-demand video encoding requires decoder restart inspection.");
                }
                engine.AddVideoDecoder(settings.Decoder);
                using VideoSegmentPlan intervals = VideoSegmentPlanner.Create(reader, video.StreamIndex,
                    options.Planning.TargetDuration, allocator, cancellationToken);
                if (intervals.Count > options.Planning.MaximumSegments)
                {
                    throw new NotSupportedException("The video segment count exceeds the configured limit.");
                }
                windows = intervals.Select((range, number) => new HlsVideoWindow(number, range.Start, range.Duration)).ToArray();
                using VideoPreparation prepared = new(settings.InputFormat,
                    video.DisplayMatrix ?? throw new NotSupportedException("Video encoding requires a declared display transform."),
                    allocator, settings.Preparation);
                using H264Encoder encoder = H264Encoder.Create(prepared.OutputFormat, windows[0].Start.TimeBase, allocator, settings.Encoder);
                outputVideo = encoder.Stream;
                RequireTransport(outputVideo, allocator, options);
            }

            HlsEncodedAudioTrack? encodedAudio = null;
            string? audioReason = null;
            EncodedStreamInfo? outputAudio = audio;
            if (audio is not null)
            {
                audioReason = AudioRestriction(audio, allocator, options);
                if (!ShouldCopy(options.AudioMode, audioReason))
                {
                    HlsAacEncoding settings = options.AudioEncoding ?? throw new NotSupportedException(
                        $"Supply audio encoding settings. {audioReason}");
                    engine.AddAudioDecoder(settings.Decoder);
                    encodedAudio = new(reader, settings, new(windows[0].Start, windows[^1].End), allocator, 1, 2);
                    outputAudio = encodedAudio.Definition.Stream;
                    RequireTransport(outputAudio, allocator, options);
                }
            }
            else if (options.AudioMode != HlsTrackMode.Automatic)
            {
                throw new ArgumentException("Select an audio stream before requesting an audio operation.", nameof(options));
            }
            HlsVodSegment[] segments = await HlsVodIndex.BuildAsync(reader, allocator, options, windows, copies,
                encodedAudio is null ? audio : null, encodedAudio is not null, cancellationToken).ConfigureAwait(false);
            return new(reader, allocator, engine.Build(), options, segments, outputVideo, outputAudio, encodedAudio,
                videoReason, audioReason, container);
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
            if (options.VideoEncoding is HlsAvcEncoding encoding)
            {
                VideoFormat format = encoding.InputFormat;
                VideoPreparationOptions settings = encoding.Preparation;
                if (format.Width > settings.MaximumWidth || format.Height > settings.MaximumHeight ||
                    settings.FitEvenDimensions && ((format.Width | format.Height) & 1) != 0 ||
                    settings.SourceColorInterpretation is not null ||
                    settings.InterlacedField.HasValue && format.ScanMode != VideoScanMode.Progressive ||
                    settings.OutputPixelFormat is VideoPixelFormat pixel && pixel != format.PixelFormat)
                {
                    return "The requested video preparation requires encoding.";
                }
            }
            return MpegTsWriter.GetUnsupportedReason(video, allocator, options.Transport);
        }

        private static string? AudioRestriction(EncodedStreamInfo audio, MediaBufferAllocator allocator, HlsVodOptions options)
        {
            if (options.RequireAac && audio.CodecId != "aac") { return "The rendition requires AAC."; }
            if (options.AudioEncoding is HlsAacEncoding settings &&
                (settings.FillGapsWithSilence || settings.Channels is int channels && channels != settings.InputFormat.Channels.Count))
            {
                return "The requested audio preparation requires encoding.";
            }
            return MpegTsWriter.GetUnsupportedReason(audio, allocator, options.Transport);
        }

        private static EncodedStreamInfo Select(IIndexedPacketTimingReader reader, int index, MediaKind kind) =>
            reader.Streams.SingleOrDefault(item => item.StreamIndex == index && item.Kind == kind)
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

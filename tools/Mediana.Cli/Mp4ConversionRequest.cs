// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Containers.Mp4;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.IO;
using Mediana.Processing;
using Microsoft.Extensions.Logging;

namespace Mediana.Cli
{
    internal record Mp4ConversionRequest(H264EncoderOptions Encoder, VideoConversionOptions Video, AudioConversionOptions Audio) : ConversionRequest
    {
        public static ConversionRequest Create(VideoConversionOptions video, AudioConversionOptions audio)
        {
            if (audio.Codec is not (null or AudioCodecMode.Aac) || (video.VideoOnly && audio.IsSpecified))
            { throw new ArgumentException("MP4 video encoding supports AAC audio or --video-only."); }
            if (audio.Channels is not (null or 1 or 2)) { throw new ArgumentOutOfRangeException(nameof(audio), "Select one or two output channels."); }
            switch (video.Codec)
            {
                case VideoCodecMode.Copy when video.IsSpecified || audio.IsSpecified:
                    throw new ArgumentException("Whole-file MP4 copy cannot apply encoding options.");
                case VideoCodecMode.Copy:
                case VideoCodecMode.Automatic when video.Quality is null && video.BufferMs is null:
                    return new Mp4FileRequest(video, audio);
                case VideoCodecMode.Automatic:
                case VideoCodecMode.H264:
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(video));
            }
            if (video.Quality.HasValue && (video.Quantizer.HasValue || video.BitRate.HasValue))
            { throw new ArgumentException("Select adaptive video quality, fixed QP or bitrate control."); }
            H264RateControlOptions? rate = VideoRateOptions.Create(video.BitRate, video.BufferMs);
            H264EncoderOptions encoder = new()
            {
                Quantizer = video.Quality ?? video.Quantizer ?? 20,
                EntropyCoding = H264EntropyCoding.Cabac,
                TemporalQuantization = video.Quantizer is null && rate is null,
                RateControl = rate
            };
            return new Mp4ConversionRequest(encoder, video, audio);
        }

        public override async Task<int> ExecuteAsync(string input, CommandOutputFile output, int? stream, ILogger logger,
            TextWriter writer, CancellationToken token)
        {
            MediaBufferAllocator allocator = CommandMediaResources.CreateAllocator();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(input));
            MediaEngine engine = AudioEngineFactory.AddDecoders(ContainerEngineFactory.CreateVideoBuilder(logger, Mp4TimestampMode.LinearMovie))
                .AddVideoEncoder(new H264EncoderFactory(Encoder))
                .AddAudioEncoder(AudioEngineFactory.CreateAacEncoder(Audio.BitRate ?? 128000, logger))
                .AddContainerWriter(new Mp4WriterFactory()).Build();
            MovieTranscodeOptions options = new()
            {
                AudioChannels = Audio.Channels,
                DownmixSurroundToStereo = true,
                AssumeConventionalSurroundOrder = true,
                StreamIndex = stream,
                OmitAudio = Video.VideoOnly,
                FitEvenDimensions = true,
                MaximumWidth = Video.Width,
                MaximumHeight = Video.Height,
                Input = CommandMediaResources.OpenOptions,
                InterlacedField = VideoFieldSelection.Leading,
                BufferPreparedFrames = Environment.ProcessorCount > 1,
                OutputPixelFormat = VideoPixelFormat.Yuv420P8,
                ColorResolver = VideoColorPolicy.ResolveForEncoding,
                WarningHandler = message => logger.LogWarning("{Warning}", message),
                RgbConversion = new()
            };
            MediaProgress progress = new(logger, TimeProvider.System);
            await output.WriteAsync(async destination =>
            {
                MediaProcessingResult result = await engine.TranscodeMovieAsync(source, destination, "h264", "aac", "mp4",
                    allocator, options, progress.Report, token);
                await writer.WriteLineAsync($"MP4 faststart: {result.Tracks.Count} tracks; {result.Packets} packets.");
            }, token);
            return 0;
        }
    }
}

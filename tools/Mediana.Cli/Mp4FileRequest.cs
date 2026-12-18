// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Mp4;
using Mediana.IO;
using Microsoft.Extensions.Logging;

namespace Mediana.Cli
{
    internal record Mp4FileRequest(VideoConversionOptions Video, AudioConversionOptions Audio) : ConversionRequest
    {
        public override async Task<int> ExecuteAsync(string input, CommandOutputFile output, int? stream,
            ILogger logger, TextWriter writer, CancellationToken token)
        {
            if (Video.Codec == VideoCodecMode.Copy && stream is not null)
            {
                throw new ArgumentException("MP4 faststart copy includes every track.");
            }
            await using FileStream file = File.OpenRead(input);
            await output.WriteAsync(async destination =>
            {
                if (!Video.IsSpecified && !Audio.IsSpecified && stream is null)
                {
                    await using RandomAccessStreamByteSource source = new(file, leaveOpen: true);
                    if (await Mp4FastStart.TryCopyAsync(source, destination, CommandMediaResources.CreateAllocator(), token))
                    {
                        await writer.WriteLineAsync("MP4 faststart: all tracks copied.");
                        return;
                    }
                }
                if (Video.Codec == VideoCodecMode.Copy)
                {
                    throw new NotSupportedException("Whole-file copy requires a non-fragmented MP4 movie.");
                }
                MediaConversionResult result = await MediaFile.ConvertAsync(file, destination, new(MediaOutputFormat.Mp4)
                {
                    VideoStreamIndex = stream,
                    IncludeAudio = !Video.VideoOnly,
                    MaximumWidth = Video.Width,
                    MaximumHeight = Video.Height,
                    VideoQuantizer = Video.Quantizer,
                    VideoBitRate = Video.BitRate,
                    AudioBitRate = Audio.BitRate ?? Audio.Codec switch
                    {
                        null => null,
                        AudioCodecMode.Aac => 128000,
                        _ => throw new ArgumentOutOfRangeException(nameof(Audio))
                    },
                    AudioChannels = Audio.Channels,
                    WarningHandler = message => logger.LogWarning("{Warning}", message)
                }, token);
                await writer.WriteLineAsync($"MP4 faststart: video {Mode(result.CopiedVideo)}, audio {Mode(result.CopiedAudio)}.");
            }, token);
            return 0;
        }

        private static string Mode(bool? copied) => copied switch
        {
            true => "copied",
            false => "encoded",
            null => "absent"
        };
    }
}

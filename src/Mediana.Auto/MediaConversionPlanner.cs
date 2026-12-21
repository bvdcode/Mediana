// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;
using Mediana.Processing;

namespace Mediana
{
    internal class MediaConversionPlanner(MediaEngine engine, ContainerSession container, MediaOutputProfile output,
        MediaTimeRange? selection)
    {
        private readonly MediaConversionOptions options = output.Options;

        internal async ValueTask<MediaTrackRequest> VideoAsync(EncodedStreamInfo video, CancellationToken token)
        {
            VideoPreparationOptions preparation = options.Preparation();
            if (!options.EncodeVideo)
            {
                VideoFormat? format = video.VideoFormat;
                if (options.Resize || output.Writer is Mp4WriterFactory)
                {
                    format ??= await engine.ReadOpeningFormatAsync(container, video, token).ConfigureAwait(false);
                }
                if (format is null || preparation.FitsDimensions(format, video.DisplayMatrix ?? VideoDisplayMatrix.Identity))
                {
                    PacketCopyRequest? copy = await PlanCopyAsync(video, 0, format, token).ConfigureAwait(false);
                    if (copy is not null)
                    {
                        return copy;
                    }
                }
            }

            return new VideoEncodingRequest(video.StreamIndex, 0, new H264EncoderFactory(options.VideoEncoder()), preparation)
            {
                OverlapPreparation = true
            };
        }

        internal async ValueTask<MediaTrackRequest> AudioAsync(EncodedStreamInfo audio, int index, CancellationToken token)
        {
            if (!options.EncodeAudio)
            {
                PacketCopyRequest? copy = await PlanCopyAsync(audio, index, null, token).ConfigureAwait(false);
                if (copy is not null)
                {
                    return copy;
                }
            }

            return new AudioEncodingRequest(audio.StreamIndex, index, output.AudioEncoder, options.AudioChannels)
            {
                DownmixSurroundToStereo = true,
                AssumeConventionalSurroundOrder = true,
                WarningHandler = options.WarningHandler
            };
        }

        private async ValueTask<PacketCopyRequest?> PlanCopyAsync(EncodedStreamInfo stream, int index,
            VideoFormat? format, CancellationToken token)
        {
            if (output.Writer is not Mp4WriterFactory && !output.CanCopySequential(stream, container.Allocator))
            {
                return null;
            }
            int source = stream.StreamIndex;
            IndexedPacketRange range = new(0, container.GetPacketCount(source));
            if (selection is MediaTimeRange interval)
            {
                try
                {
                    range = await container.UseIndexedReaderAsync(reader => engine.PlanCopyRangeAsync(reader,
                        stream, interval, PacketCopyAlignment.Exact, null, container.Allocator, token).AsTask()).ConfigureAwait(false);
                }
                catch (NotSupportedException error) when (MediaReadErrors.Classify(error) == MediaReadErrorKind.Unsupported)
                {
                    options.WarningHandler?.Invoke($"Encoding stream {source}: {error.Message}");
                    return null;
                }
            }
            if (output.Writer is Mp4WriterFactory)
            {
                if (container.Reader is not IIndexedPacketTimingReader timing)
                {
                    return null;
                }
                string? restriction = Mp4WriterFactory.GetCopyRestriction(timing, source, range.FirstPacket,
                    range.PacketCount, format, token);
                if (restriction is not null)
                {
                    options.WarningHandler?.Invoke($"Encoding stream {source}: {restriction}");
                    return null;
                }
            }
            return new(source, index) { PlannedRange = range, OpeningFormat = format };
        }
    }
}

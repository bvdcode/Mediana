// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Containers.Avi
{
    public partial class AviReader
    {
        private static EncodedStreamInfo? CreateIntraBitmapVideoStream(int streamIndex, uint sampleSize, TimeBase clock,
            MediaDuration duration, ReadOnlySpan<byte> format, VideoAspectRatioDescription? aspectRatio, uint compression)
        {
            string codecId;
            EncodedStreamFormat packetFormat;
            if (HuffYuvConfiguration.IsBitmapCompression(compression))
            {
                codecId = HuffYuvConfiguration.CodecId;
                packetFormat = StreamFormats.HuffYuv;
            }
            else if (FfvHuffConfiguration.IsBitmapCompression(compression))
            {
                codecId = FfvHuffConfiguration.CodecId;
                packetFormat = StreamFormats.FfvHuff;
            }
            else if (UtVideoConfiguration.IsBitmapCompression(compression))
            {
                codecId = UtVideoConfiguration.CodecId;
                packetFormat = StreamFormats.UtVideo;
            }
            else if (LagarithConfiguration.IsBitmapCompression(compression))
            {
                codecId = LagarithConfiguration.CodecId;
                packetFormat = StreamFormats.Lagarith;
            }
            else
            {
                return null;
            }
            if (sampleSize != 0)
            {
                throw new InvalidDataException($"AVI {codecId} requires one variable-size picture per chunk.");
            }
            return new(streamIndex, MediaKind.Video, codecId, packetFormat, clock, format,
                VideoDisplayMatrix.Identity, duration, aspectRatioDescription: aspectRatio)
            {
                CodecFourCc = compression
            };
        }
    }
}

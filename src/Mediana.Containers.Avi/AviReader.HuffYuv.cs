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
        private static EncodedStreamInfo CreateHuffYuvStream(int streamIndex, uint sampleSize, TimeBase clock,
            MediaDuration duration, ReadOnlySpan<byte> format, VideoAspectRatioDescription? aspectRatio, uint compression)
        {
            if (sampleSize != 0)
            {
                throw new InvalidDataException("AVI HuffYUV requires one variable-size picture per chunk.");
            }
            return new(streamIndex, MediaKind.Video, HuffYuvConfiguration.CodecId, StreamFormats.HuffYuv, clock, format,
                VideoDisplayMatrix.Identity, duration, aspectRatioDescription: aspectRatio)
            {
                CodecFourCc = compression
            };
        }
    }
}

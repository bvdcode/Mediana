// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Matroska
{
    internal readonly record struct MatroskaMpegAudioHeader(MpegAudioVersion Version, int SampleRate, int ChannelCount,
        int FrameBytes, int SamplesPerFrame)
    {
        public const int HeaderBytes = Mp3FrameHeader.HeaderBytes;

        public static MatroskaMpegAudioHeader Read(string codecId, ReadOnlySpan<byte> data, int frameBytes)
        {
            if (data.Length < HeaderBytes)
            {
                throw new InvalidDataException("The Matroska MPEG audio frame header is truncated.");
            }
            MatroskaMpegAudioHeader header;
            switch (codecId)
            {
                case Mp2FrameHeader.CodecId:
                    Mp2FrameHeader layer2 = Mp2FrameHeader.Read(data[..HeaderBytes]);
                    header = new(layer2.Version, layer2.SampleRate, layer2.ChannelCount, layer2.FrameBytes, Mp2FrameHeader.SamplesPerFrame);
                    break;
                case Mp3FrameHeader.CodecId:
                    Mp3FrameHeader layer3 = Mp3FrameHeader.Read(data[..HeaderBytes]);
                    header = new(layer3.Version, layer3.SampleRate, layer3.ChannelCount, layer3.FrameBytes, layer3.SamplesPerFrame);
                    break;
                default:
                    throw new InvalidOperationException("The Matroska MPEG audio layer is invalid.");
            }
            if (header.FrameBytes != frameBytes)
            {
                throw new InvalidDataException("A Matroska MPEG audio frame must contain exactly one complete frame of its declared layer.");
            }
            return header;
        }
    }
}

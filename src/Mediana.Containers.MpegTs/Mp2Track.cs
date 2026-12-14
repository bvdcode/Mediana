// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Containers.MpegTs
{
    internal static class Mp2Track
    {
        public static AudioStreamMetadata CreateMetadata(Mp2FrameHeader header) =>
            new(header.SampleRate, header.ChannelCount, channelOrder: header.GetChannelOrder())
            {
                CodecProfile = new("Layer II")
            };

        public static IReadOnlyList<EncodedStreamInfo> CreateElementaryStream(Mp2FrameHeader header, ReadOnlySpan<byte> configuration,
            EncodedStreamFormat format, MediaDuration? duration = null)
        {
            TimeBase clock = new(1, header.SampleRate);
            return Array.AsReadOnly(new[]
            {
                new EncodedStreamInfo(0, MediaKind.Audio, Mp2FrameHeader.CodecId, format, clock, configuration, codedDuration: duration)
                {
                    PresentationOrigin = new(0, clock)
                }
            });
        }
    }
}

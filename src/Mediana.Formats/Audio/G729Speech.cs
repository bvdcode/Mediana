// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Formats.Audio
{
    /// <summary>G.729 and G.729 Annex A 8 kbps speech frames in network byte order.</summary>
    public static class G729Speech
    {
        public const string CodecId = "g729";
        public const int SampleRate = 8000;
        public const int SamplesPerFrame = 80;
        public const int BytesPerFrame = 10;
        public static TimeBase SampleClock { get; } = new(1, SampleRate);

        public static EncodedStreamInfo CreateStreamInfo(int streamIndex = 0) =>
            new(streamIndex, MediaKind.Audio, CodecId, StreamFormats.G729Speech, SampleClock);

        public static int GetFrameCount(int payloadBytes)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(payloadBytes);
            if (payloadBytes % BytesPerFrame != 0)
            {
                throw new InvalidDataException("The G.729 payload ends in an incomplete 8 kbps speech frame.");
            }
            return payloadBytes / BytesPerFrame;
        }
    }
}

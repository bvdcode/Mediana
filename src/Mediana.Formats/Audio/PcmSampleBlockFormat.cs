// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Metadata;

namespace Mediana.Formats.Audio
{
    /// <summary>Interleaved PCM whose storage parameters are supplied by the container track.</summary>
    public record PcmSampleBlockFormat : EncodedStreamFormat
    {
        public PcmSampleBlockFormat(int sampleRate, int channelCount, int bitsPerSample, bool floatingPoint, bool bigEndian)
            : base("none", "pcm.samples", EncodedPacketBoundary.SampleBlock)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channelCount);
            SampleFormat = (floatingPoint, bitsPerSample) switch
            {
                (false, 8) => AudioSampleFormat.Unsigned8,
                (false, 16) => AudioSampleFormat.Signed16,
                (false, 24 or 32) => AudioSampleFormat.Signed32,
                (true, 32) => AudioSampleFormat.Float32,
                (true, 64) => AudioSampleFormat.Float64,
                _ => throw new NotSupportedException("Unsupported PCM sample representation.")
            };
            BlockAlignment = checked(channelCount * (bitsPerSample / 8));
            SampleRate = sampleRate;
            ChannelCount = channelCount;
            BitsPerSample = bitsPerSample;
            IsBigEndian = bigEndian;
        }

        public int SampleRate { get; }
        public int ChannelCount { get; }
        public int BitsPerSample { get; }
        public int BlockAlignment { get; }
        public AudioSampleFormat SampleFormat { get; }
        public bool IsBigEndian { get; }

        public AudioStreamMetadata GetMetadata() => new(SampleRate, ChannelCount, BitsPerSample, GetChannelOrder());

        internal virtual string[]? GetChannelOrder() => ChannelCount switch
        {
            1 => ["mono"],
            2 => ["front-left", "front-right"],
            _ => null
        };
    }
}

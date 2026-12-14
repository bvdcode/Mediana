// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Formats.Audio
{
    /// <summary>Mono 8 kHz G.726 with a specific bit rate and codeword packing.</summary>
    public class G726Configuration
    {
        public const string CodecId = "g726";
        public const int SampleRate = 8000;
        public static TimeBase SampleClock { get; } = new(1, SampleRate);

        public G726Configuration(int bitRate, G726Packing packing)
        {
            if (bitRate is not (16000 or 24000 or 32000 or 40000))
            {
                throw new ArgumentOutOfRangeException(nameof(bitRate));
            }
            if (!Enum.IsDefined(packing))
            {
                throw new ArgumentOutOfRangeException(nameof(packing));
            }
            BitsPerSample = bitRate / SampleRate;
            Packing = packing;
        }

        public int BitsPerSample { get; }
        public G726Packing Packing { get; }
        public int BitRate => BitsPerSample * SampleRate;
        public int SamplesPerPackingGroup => 8 / (BitsPerSample & -BitsPerSample);
        public int BytesPerPackingGroup => SamplesPerPackingGroup * BitsPerSample / 8;

        public int GetSampleCapacity(int payloadBytes)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(payloadBytes);
            return checked((int)((long)payloadBytes * 8 / BitsPerSample));
        }

        public int GetPayloadSize(int sampleCount)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(sampleCount);
            return (int)(((long)sampleCount * BitsPerSample + 7) / 8);
        }

        public EncodedStreamInfo CreateStreamInfo(TimeBase timeBase, int streamIndex = 0) =>
            new(streamIndex, MediaKind.Audio, CodecId, StreamFormats.G726, timeBase,
                [(byte)BitsPerSample, (byte)Packing]);

        public static G726Configuration? ReadStream(EncodedStreamInfo stream, out string? unsupportedReason)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Audio || stream.CodecId != CodecId)
            {
                unsupportedReason = "The stream is not G.726 audio.";
                return null;
            }
            if (stream.Format == StreamFormats.WaveG726)
            {
                WaveCompressedAudioConfiguration? wave = WaveCompressedAudioConfiguration.ReadWaveFormat(stream.Configuration.Span);
                if (wave?.Encoding != WaveCompressedAudioEncoding.G726)
                {
                    unsupportedReason = "The WAVE format tag does not match G.726.";
                    return null;
                }
                unsupportedReason = null;
                return new(wave.CodeBits * SampleRate, G726Packing.MostSignificantFirst);
            }

            unsupportedReason = StreamFormats.G726.GetUnsupportedReason(stream.Format);
            if (unsupportedReason is not null)
            {
                return null;
            }
            ReadOnlySpan<byte> bytes = stream.Configuration.Span;
            if (bytes.Length != 2 || bytes[0] is < 2 or > 5 || !Enum.IsDefined((G726Packing)bytes[1]))
            {
                unsupportedReason = "The G.726 payload configuration is invalid.";
                return null;
            }
            return new(bytes[0] * SampleRate, (G726Packing)bytes[1]);
        }
    }
}

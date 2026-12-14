// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Formats.Audio
{
    /// <summary>G.722 mono payload configuration, including the 8 kHz low-band PCM interface.</summary>
    public class G722Configuration
    {
        public const string CodecId = "g722";
        public const int WidebandSampleRate = 16000;
        public const int NarrowbandSampleRate = 8000;
        /// <summary>RTP clock for a standard G.722 payload carrying 16 kHz audio.</summary>
        public static TimeBase RtpTimeBase { get; } = new(1, 8000);
        public static G722Configuration Wideband64 { get; } = new();

        public G722Configuration(int bitRate = 64000, G722Packing packing = G722Packing.OctetAligned,
            int sampleRate = WidebandSampleRate)
        {
            if (bitRate is not (48000 or 56000 or 64000))
            {
                throw new ArgumentOutOfRangeException(nameof(bitRate));
            }
            if (!Enum.IsDefined(packing))
            {
                throw new ArgumentOutOfRangeException(nameof(packing));
            }
            if (sampleRate is not (NarrowbandSampleRate or WidebandSampleRate))
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate));
            }
            BitsPerCode = bitRate / NarrowbandSampleRate;
            SampleRate = sampleRate;
            Packing = packing;
        }

        public int BitRate => BitsPerCode * NarrowbandSampleRate;
        public int SampleRate { get; }
        public G722Packing Packing { get; }
        public int SamplesPerCode => SampleRate / NarrowbandSampleRate;
        public int BitsPerCode { get; }

        public EncodedStreamInfo CreateStreamInfo(TimeBase timeBase, int streamIndex = 0) =>
            new(streamIndex, MediaKind.Audio, CodecId, StreamFormats.G722, timeBase,
                [(byte)BitsPerCode, (byte)Packing, (byte)SamplesPerCode]);

        public static G722Configuration? ReadStream(EncodedStreamInfo stream, out string? unsupportedReason)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Audio || stream.CodecId != CodecId)
            {
                unsupportedReason = "The stream is not G.722 audio.";
                return null;
            }
            if (stream.Format == StreamFormats.WaveG722)
            {
                if (WaveCompressedAudioConfiguration.ReadWaveFormat(stream.Configuration.Span)?.Encoding != WaveCompressedAudioEncoding.G722)
                {
                    unsupportedReason = "The WAVE format tag does not match G.722.";
                    return null;
                }
                unsupportedReason = null;
                return Wideband64;
            }
            unsupportedReason = StreamFormats.G722.GetUnsupportedReason(stream.Format);
            if (unsupportedReason is not null)
            {
                return null;
            }
            ReadOnlySpan<byte> bytes = stream.Configuration.Span;
            if (bytes.Length != 3 || bytes[0] is < 6 or > 8 ||
                !Enum.IsDefined((G722Packing)bytes[1]) || bytes[2] is not (1 or 2))
            {
                unsupportedReason = "The G.722 payload configuration is invalid.";
                return null;
            }
            return new(bytes[0] * NarrowbandSampleRate, (G722Packing)bytes[1], bytes[2] * NarrowbandSampleRate);
        }

        public int GetPayloadSize(int samples)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(samples);
            long codes = ((long)samples + SamplesPerCode - 1) / SamplesPerCode;
            return Packing == G722Packing.Packed ? (int)((codes * BitsPerCode + 7) / 8) : (int)codes;
        }

        public int GetSampleCapacity(int payloadBytes)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(payloadBytes);
            long codes = Packing == G722Packing.Packed ? (long)payloadBytes * 8 / BitsPerCode : payloadBytes;
            return checked((int)(codes * SamplesPerCode));
        }
    }
}

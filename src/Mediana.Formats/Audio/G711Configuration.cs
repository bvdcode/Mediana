// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Formats.Audio
{
    /// <summary>Interleaved G.711 with one octet per sample and channel.</summary>
    public class G711Configuration
    {
        public G711Configuration(WaveCompressedAudioEncoding encoding, int sampleRate, int channelCount)
        {
            if (encoding is not (WaveCompressedAudioEncoding.ALaw or WaveCompressedAudioEncoding.MuLaw))
            {
                throw new ArgumentOutOfRangeException(nameof(encoding));
            }
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channelCount);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(channelCount, WaveCompressedAudioConfiguration.MaximumChannels);
            if ((long)sampleRate * channelCount > uint.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate));
            }
            Encoding = encoding;
            SampleRate = sampleRate;
            ChannelCount = channelCount;
        }

        public WaveCompressedAudioEncoding Encoding { get; }
        public int SampleRate { get; }
        public int ChannelCount { get; }
        public string CodecId => WaveCompressedAudioConfiguration.GetCodecId(Encoding);
        public EncodedStreamFormat Format => WaveCompressedAudioConfiguration.GetStreamFormat(Encoding);

        public int GetSampleCount(int byteCount)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(byteCount);
            if (byteCount % ChannelCount != 0)
            {
                throw new InvalidDataException("The G.711 payload ends in an incomplete channel group.");
            }
            return byteCount / ChannelCount;
        }

        public byte[] WriteWaveFormat()
        {
            byte[] format = new byte[16];
            BinaryPrimitives.WriteUInt16LittleEndian(format, (ushort)Encoding);
            BinaryPrimitives.WriteUInt16LittleEndian(format.AsSpan(2), (ushort)ChannelCount);
            BinaryPrimitives.WriteInt32LittleEndian(format.AsSpan(4), SampleRate);
            BinaryPrimitives.WriteUInt32LittleEndian(format.AsSpan(8), (uint)SampleRate * (uint)ChannelCount);
            BinaryPrimitives.WriteUInt16LittleEndian(format.AsSpan(12), (ushort)ChannelCount);
            BinaryPrimitives.WriteUInt16LittleEndian(format.AsSpan(14), 8);
            return format;
        }

        public EncodedStreamInfo CreateStreamInfo(TimeBase timeBase, int streamIndex = 0, MediaDuration? duration = null) =>
            new(streamIndex, MediaKind.Audio, CodecId, Format, timeBase, WriteWaveFormat(), codedDuration: duration);

        public static G711Configuration? ReadAiff(ReadOnlySpan<byte> configuration)
        {
            if (configuration.Length < 26 || !configuration[..4].SequenceEqual("AIFC"u8))
            {
                return null;
            }
            WaveCompressedAudioEncoding encoding;
            ReadOnlySpan<byte> tag = configuration.Slice(22, 4);
            if (tag.SequenceEqual("alaw"u8) || tag.SequenceEqual("ALAW"u8))
            {
                encoding = WaveCompressedAudioEncoding.ALaw;
            }
            else if (tag.SequenceEqual("ulaw"u8) || tag.SequenceEqual("ULAW"u8))
            {
                encoding = WaveCompressedAudioEncoding.MuLaw;
            }
            else
            {
                return null;
            }
            ReadOnlySpan<byte> common = PcmConfiguration.ReadAiffCommon(configuration, out _);
            int channels = BinaryPrimitives.ReadInt16BigEndian(common);
            int precision = BinaryPrimitives.ReadInt16BigEndian(common[6..]);
            if (channels is < 1 or > WaveCompressedAudioConfiguration.MaximumChannels || precision is not (8 or 16))
            {
                throw new InvalidDataException("AIFF-C G.711 requires 1 to 32 channels and 8- or 16-bit sample precision.");
            }
            int rate = PcmConfiguration.ReadAiffRate(common.Slice(8, 10))
                ?? throw new NotSupportedException("AIFF-C G.711 requires a positive integral sample rate.");
            return new(encoding, rate, channels);
        }
    }
}

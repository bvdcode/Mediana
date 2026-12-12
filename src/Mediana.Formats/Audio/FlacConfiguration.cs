// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Globalization;

namespace Mediana.Formats.Audio
{
    /// <summary>Immutable native FLAC STREAMINFO. A zero total sample count means unknown.
    /// The stored MD5 is descriptive; parsing does not verify decoded audio integrity.</summary>
    public class FlacConfiguration
    {
        public const string CodecId = "flac";
        public const int StreamInfoBytes = 34;
        internal const int MaximumFrameSizeField = 0xffffff;
        internal const long MaximumSampleCount = (1L << 36) - 1;
        internal const string ChannelMaskCommentName = "WAVEFORMATEXTENSIBLE_CHANNEL_MASK";

        private FlacConfiguration(ReadOnlySpan<byte> data)
        {
            MinimumBlockSize = BinaryPrimitives.ReadUInt16BigEndian(data);
            MaximumBlockSize = BinaryPrimitives.ReadUInt16BigEndian(data[2..]);
            MinimumFrameBytes = ReadUInt24(data[4..]);
            MaximumFrameBytes = ReadUInt24(data[7..]);
            ulong audio = BinaryPrimitives.ReadUInt64BigEndian(data[10..]);
            SampleRate = (int)(audio >> 44);
            ChannelCount = (int)((audio >> 41) & 7) + 1;
            BitsPerSample = (int)((audio >> 36) & 31) + 1;
            TotalSamples = (long)(audio & (ulong)MaximumSampleCount);
            Md5 = data[18..].ToArray();
            if (MinimumBlockSize < 16 || MaximumBlockSize < MinimumBlockSize || BitsPerSample < 4
                || (MinimumFrameBytes != 0 && MaximumFrameBytes != 0 && MinimumFrameBytes > MaximumFrameBytes))
            {
                throw new InvalidDataException("The FLAC STREAMINFO block sizes, frame sizes or sample precision are invalid.");
            }
            if (SampleRate == 0)
            {
                throw new NotSupportedException("FLAC non-audio streams without a sample rate are not supported.");
            }
        }

        public int MinimumBlockSize { get; }
        public int MaximumBlockSize { get; }
        public int MinimumFrameBytes { get; }
        public int MaximumFrameBytes { get; }
        public int SampleRate { get; }
        public int ChannelCount { get; }
        public int BitsPerSample { get; }
        public long TotalSamples { get; }
        public ReadOnlyMemory<byte> Md5 { get; }

        /// <summary>Speaker mask for the default FLAC channel order, before any Vorbis comment override.</summary>
        public uint DefaultChannelMask => ChannelCount switch
        {
            1 => 0x4,
            2 => 0x3,
            3 => 0x7,
            4 => 0x33,
            5 => 0x37,
            6 => 0x3f,
            7 => 0x70f,
            8 => 0x63f,
            _ => throw new InvalidOperationException("The FLAC channel count is invalid.")
        };

        public static FlacConfiguration ReadStreamInfo(ReadOnlySpan<byte> data)
        {
            if (data.Length != StreamInfoBytes)
            {
                throw new InvalidDataException("FLAC STREAMINFO must contain exactly 34 bytes.");
            }
            return new FlacConfiguration(data);
        }

        internal static byte[] CreateFixedBlockStreamInfo(int blockSize, int sampleRate, int channelCount, int bitsPerSample)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(blockSize, 16);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(blockSize, ushort.MaxValue);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(sampleRate, 1048575);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channelCount);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(channelCount, 8);
            ArgumentOutOfRangeException.ThrowIfLessThan(bitsPerSample, 4);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(bitsPerSample, 32);
            byte[] data = new byte[StreamInfoBytes];
            BinaryPrimitives.WriteUInt16BigEndian(data, (ushort)blockSize);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), (ushort)blockSize);
            ulong fields = ((ulong)sampleRate << 44) | ((ulong)(channelCount - 1) << 41) | ((ulong)(bitsPerSample - 1) << 36);
            BinaryPrimitives.WriteUInt64BigEndian(data.AsSpan(10), fields);
            return data;
        }

        internal static void WriteStreamTotals(Span<byte> info, int minimumFrameBytes, int maximumFrameBytes, long samples)
        {
            WriteUInt24(info[4..], minimumFrameBytes);
            WriteUInt24(info[7..], maximumFrameBytes);
            Span<byte> audio = info[10..];
            ulong fields = BinaryPrimitives.ReadUInt64BigEndian(audio) & ~(ulong)MaximumSampleCount;
            BinaryPrimitives.WriteUInt64BigEndian(audio, fields | (ulong)samples);
        }

        /// <summary>Returns the speaker labels in the default FLAC sample order.</summary>
        public string[] GetDefaultChannelOrder() => ChannelCount switch
        {
            1 => ["front-center"],
            2 => ["front-left", "front-right"],
            3 => ["front-left", "front-right", "front-center"],
            4 => ["front-left", "front-right", "back-left", "back-right"],
            5 => ["front-left", "front-right", "front-center", "back-left", "back-right"],
            6 => ["front-left", "front-right", "front-center", "low-frequency", "back-left", "back-right"],
            7 => ["front-left", "front-right", "front-center", "low-frequency", "back-center", "side-left", "side-right"],
            8 => ["front-left", "front-right", "front-center", "low-frequency", "back-left", "back-right", "side-left", "side-right"],
            _ => throw new InvalidOperationException("The FLAC channel count is invalid.")
        };

        internal void ValidateChannelMaskComment(string name, ReadOnlySpan<char> value)
        {
            if (!name.Equals(ChannelMaskCommentName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (!value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                || !uint.TryParse(value[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint mask))
            {
                throw new InvalidDataException("The FLAC channel mask must be a hexadecimal value preceded by 0x.");
            }
            if (mask != DefaultChannelMask)
            {
                throw new NotSupportedException("Custom FLAC channel masks are not supported.");
            }
        }

        private static int ReadUInt24(ReadOnlySpan<byte> data) => data[0] << 16 | data[1] << 8 | data[2];

        private static void WriteUInt24(Span<byte> field, int value)
        {
            field[0] = (byte)(value >> 16);
            BinaryPrimitives.WriteUInt16BigEndian(field[1..], (ushort)value);
        }
    }
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Formats.Audio
{
    /// <summary>An indexed-bitrate MPEG-1 or MPEG-2 Layer II audio frame header.</summary>
    public readonly record struct Mp2FrameHeader
    {
        public const string CodecId = "mp2";
        public const int HeaderBytes = 4;
        public const int SamplesPerFrame = 1152;
        public const int MaximumIndexedFrameBytes = 144 * 384_000 / 32_000 + 1;

        private static ReadOnlySpan<ushort> Mpeg1Rates => [0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384];
        private static ReadOnlySpan<ushort> Mpeg2Rates => [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
        private static ReadOnlySpan<ushort> SampleRates => [44100, 48000, 32000];
        private readonly uint word;

        private Mp2FrameHeader(uint word)
        {
            this.word = word;
            Version = (word & 0x80000u) != 0 ? MpegAudioVersion.Mpeg1 : MpegAudioVersion.Mpeg2;
            int index = (int)(word >> 12 & 15);
            BitRate = 1000 * (Version == MpegAudioVersion.Mpeg1 ? Mpeg1Rates[index] : Mpeg2Rates[index]);
            SampleRate = SampleRates[(int)(word >> 10 & 3)] >> (Version == MpegAudioVersion.Mpeg1 ? 0 : 1);
        }

        public MpegAudioVersion Version { get; }
        public int BitRate { get; }
        public int SampleRate { get; }
        public int FrameBytes => 144 * BitRate / SampleRate + (int)(word >> 9 & 1);
        public bool HasCrc => (word & 0x10000) == 0;
        public int ChannelCount => (word >> 6 & 3) == 3 ? 1 : 2;
        public int? JointStereoBound => (word >> 6 & 3) == 1 ? 4 * (1 + (int)(word >> 4 & 3)) : null;
        public int Emphasis => (int)(word & 3);

        public string[] GetChannelOrder() => ChannelCount == 1 ? ["front-center"] : ["front-left", "front-right"];

        public static Mp2FrameHeader Read(ReadOnlySpan<byte> data) =>
            TryRead(data, out Mp2FrameHeader header) ? header
                : throw new InvalidDataException("An indexed-bitrate MPEG-1 or MPEG-2 Layer II header is required.");

        public static bool TryRead(ReadOnlySpan<byte> data, out Mp2FrameHeader header)
        {
            header = default;
            if (data.Length < HeaderBytes)
            {
                return false;
            }
            uint word = BinaryPrimitives.ReadUInt32BigEndian(data);
            if ((word & 0xfff60000u) != 0xfff40000u || (word >> 12 & 15) is 0 or 15 ||
                (word >> 10 & 3) == 3 || (word & 3) == 2)
            {
                return false;
            }
            header = new(word);
            return true;
        }

        /// <summary>Tests whether two headers describe compatible synthesis state and PCM format.</summary>
        public bool MatchesStream(Mp2FrameHeader other) =>
            Version == other.Version && SampleRate == other.SampleRate && ChannelCount == other.ChannelCount;
    }
}

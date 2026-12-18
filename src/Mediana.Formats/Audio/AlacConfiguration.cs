// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Formats.Audio
{
    /// <summary>The big-endian ALACSpecificConfig supplied by the containing file.</summary>
    public record AlacConfiguration(int FrameLength, int BitDepth, int HistoryMultiplier, int InitialHistory,
        int MaximumRiceParameter, int ChannelCount, uint MaximumFrameBytes, int SampleRate)
    {
        public const string CodecId = "alac";
        public const int ByteLength = 24;
        public uint? ChannelLayoutTag { get; init; }

        public byte[] ToDecoderConfiguration()
        {
            byte[] data = new byte[ChannelLayoutTag.HasValue ? 48 : ByteLength];
            BinaryPrimitives.WriteUInt32BigEndian(data, checked((uint)FrameLength));
            data[5] = checked((byte)BitDepth);
            data[6] = checked((byte)HistoryMultiplier);
            data[7] = checked((byte)InitialHistory);
            data[8] = checked((byte)MaximumRiceParameter);
            data[9] = checked((byte)ChannelCount);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12), MaximumFrameBytes);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(20), checked((uint)SampleRate));
            if (ChannelLayoutTag is uint layout)
            {
                BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(24), 24);
                "chan"u8.CopyTo(data.AsSpan(28));
                BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(36), layout);
            }
            _ = Read(data);
            return data;
        }

        public string[] GetChannelOrder() => GetChannelOrder(out string? reason) ?? throw new NotSupportedException(reason);

        internal string[]? GetChannelOrder(out string? reason)
        {
            string[]? channels = ResolveChannelOrder();
            reason = channels is null ? "The ALAC channel layout tag is unsupported." : null;
            return channels;
        }

        private string[]? ResolveChannelOrder() => ChannelLayoutTag switch
        {
            null when ChannelCount == 1 => ["front-center"],
            null when ChannelCount == 2 => ["front-left", "front-right"],
            null => Enumerable.Range(0, ChannelCount).Select(index => $"discrete-{index}").ToArray(),
            (100u << 16) | 1 => ["front-center"],
            (101u << 16) | 2 => ["front-left", "front-right"],
            (113u << 16) | 3 => ["front-center", "front-left", "front-right"],
            (116u << 16) | 4 => ["front-center", "front-left", "front-right", "back-center"],
            (120u << 16) | 5 => ["front-center", "front-left", "front-right", "back-left", "back-right"],
            (124u << 16) | 6 => ["front-center", "front-left", "front-right", "back-left", "back-right", "low-frequency"],
            (142u << 16) | 7 => ["front-center", "front-left", "front-right", "side-left", "side-right", "back-center", "low-frequency"],
            (127u << 16) | 8 => ["front-center", "front-left-center", "front-right-center", "front-left", "front-right", "back-left", "back-right", "low-frequency"],
            _ => null
        };

        public static AlacConfiguration Read(ReadOnlySpan<byte> data) => Read(data, out string? reason) ?? throw new NotSupportedException(reason);

        internal static AlacConfiguration? Read(ReadOnlySpan<byte> data, out string? reason)
        {
            if (data.Length is not (ByteLength or 48))
            {
                throw new InvalidDataException("ALAC requires its 24-byte configuration and an optional 24-byte channel layout.");
            }
            uint frames = BinaryPrimitives.ReadUInt32BigEndian(data);
            uint rate = BinaryPrimitives.ReadUInt32BigEndian(data[20..]);
            if (frames == 0 || frames > int.MaxValue / 32 || rate == 0 || rate > int.MaxValue ||
                data[9] is < 1 or > 8 || data[8] is < 1 or > 31)
            {
                throw new InvalidDataException("The ALAC frame length, sample rate, channel count or Rice parameter is invalid.");
            }
            uint? layout = null;
            if (data.Length == 48)
            {
                if (BinaryPrimitives.ReadUInt32BigEndian(data[24..]) != 24 || !data.Slice(28, 4).SequenceEqual("chan"u8) ||
                    BinaryPrimitives.ReadUInt32BigEndian(data[32..]) != 0 || BinaryPrimitives.ReadUInt64BigEndian(data[40..]) != 0)
                {
                    throw new InvalidDataException("The ALAC channel layout record is invalid.");
                }
                layout = BinaryPrimitives.ReadUInt32BigEndian(data[36..]);
                if ((layout & 65535) != data[9])
                {
                    throw new InvalidDataException("The ALAC channel layout count disagrees with its configuration.");
                }
            }
            if (data[4] != 0 || data[5] is not (16 or 20 or 24 or 32))
            {
                reason = "ALAC requires version zero and 16, 20, 24 or 32-bit samples.";
                return null;
            }
            reason = null;
            return new((int)frames, data[5], data[6], data[7], data[8], data[9],
                BinaryPrimitives.ReadUInt32BigEndian(data[12..]), (int)rate)
            { ChannelLayoutTag = layout };
        }
    }
}

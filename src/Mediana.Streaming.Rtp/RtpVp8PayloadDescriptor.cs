// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>RFC 7741 payload descriptor. Length excludes the VP8 frame data and RTP header.</summary>
    public readonly record struct RtpVp8PayloadDescriptor(
        int Length, bool NonReference, bool StartOfPartition, byte PartitionIndex, ushort? PictureId,
        byte? TemporalBaseIndex, byte? TemporalLayer, bool LayerSync, byte? KeyIndex)
    {
        public bool StartsFrame => StartOfPartition && PartitionIndex == 0;

        /// <summary>Parses the descriptor and requires at least one byte of VP8 data after it.</summary>
        public static bool TryParse(ReadOnlySpan<byte> payload, out RtpVp8PayloadDescriptor descriptor)
        {
            descriptor = default;
            if (payload.Length < 2)
            {
                return false;
            }
            byte header = payload[0];
            int offset = 1;
            ushort? pictureId = null;
            byte? temporalBase = null;
            byte? layer = null;
            byte? key = null;
            bool sync = false;
            if ((header & 0x80) != 0)
            {
                byte flags = payload[offset++];
                bool hasLayer = (flags & 0x20) != 0;
                bool hasKey = (flags & 0x10) != 0;
                if ((flags & 0x80) != 0)
                {
                    if (offset >= payload.Length)
                    {
                        return false;
                    }
                    byte id = payload[offset++];
                    if ((id & 0x80) != 0)
                    {
                        if (offset >= payload.Length)
                        {
                            return false;
                        }
                        pictureId = (ushort)(((id & 0x7f) << 8) | payload[offset++]);
                    }
                    else
                    {
                        pictureId = id;
                    }
                }
                if ((flags & 0x40) != 0)
                {
                    if (!hasLayer || offset >= payload.Length)
                    {
                        return false;
                    }
                    temporalBase = payload[offset++];
                }
                if (hasLayer || hasKey)
                {
                    if (offset >= payload.Length)
                    {
                        return false;
                    }
                    byte value = payload[offset++];
                    if (hasLayer)
                    {
                        layer = (byte)(value >> 6);
                        sync = (value & 0x20) != 0;
                    }
                    if (hasKey)
                    {
                        key = (byte)(value & 0x1f);
                    }
                }
            }
            if (offset == payload.Length)
            {
                return false;
            }
            descriptor = new(offset, (header & 0x20) != 0, (header & 0x10) != 0, (byte)(header & 7),
                pictureId, temporalBase, layer, sync, key);
            return true;
        }
    }
}

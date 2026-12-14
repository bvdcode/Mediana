// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>RFC 9628 VP9 packet boundaries and dependencies. Length includes the optional scalability structure.</summary>
    public readonly record struct RtpVp9PayloadDescriptor(
        int Length, bool StartsFrame, bool EndsFrame, bool Predicted, bool Flexible, ushort? PictureId,
        byte? LayerIndices, byte? TemporalBaseIndex, bool NotReferenceForUpperLayers, int ReferenceCount, int SpatialLayerCount)
    {
        public int SpatialLayer => (LayerIndices.GetValueOrDefault() >> 1) & 7;
        public int TemporalLayer => LayerIndices.GetValueOrDefault() >> 5;
        public bool DependsOnLowerLayer => (LayerIndices.GetValueOrDefault() & 1) != 0;
        public bool SwitchingUpPoint => (LayerIndices.GetValueOrDefault() & 0x10) != 0;

        /// <summary>Requires a complete descriptor and at least one byte of coded data.</summary>
        public static bool TryParse(ReadOnlySpan<byte> payload, out RtpVp9PayloadDescriptor descriptor)
        {
            descriptor = default;
            if (payload.Length < 2)
            {
                return false;
            }

            byte flags = payload[0];
            int offset = 1;
            ushort? pictureId = null;
            if ((flags & 0x80) != 0)
            {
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

            bool predicted = (flags & 0x40) != 0;
            bool flexible = (flags & 0x10) != 0;
            if (flexible && pictureId is null)
            {
                return false;
            }
            byte? layer = null;
            byte? temporalBase = null;
            if ((flags & 0x20) != 0)
            {
                if (offset >= payload.Length)
                {
                    return false;
                }
                byte indices = payload[offset++];
                if ((indices & 0x0f) == 1 || (!predicted && (indices >> 5) != 0))
                {
                    return false;
                }
                layer = indices;
                if (!flexible)
                {
                    if (offset >= payload.Length)
                    {
                        return false;
                    }
                    temporalBase = payload[offset++];
                }
            }

            int references = 0;
            if (predicted && flexible)
            {
                byte reference;
                do
                {
                    if (offset >= payload.Length || references == 3)
                    {
                        return false;
                    }
                    reference = payload[offset++];
                    if ((reference >> 1) == 0)
                    {
                        return false;
                    }
                    references++;
                }
                while ((reference & 1) != 0);
            }

            int spatialLayers = 0;
            if ((flags & 2) != 0 && !TrySkipScalability(payload, ref offset, out spatialLayers))
            {
                return false;
            }
            if (offset >= payload.Length)
            {
                return false;
            }
            descriptor = new(offset, (flags & 8) != 0, (flags & 4) != 0, predicted, flexible, pictureId,
                layer, temporalBase, (flags & 1) != 0, references, spatialLayers);
            return true;
        }

        private static bool TrySkipScalability(ReadOnlySpan<byte> data, ref int offset, out int layers)
        {
            layers = 0;
            if (offset >= data.Length)
            {
                return false;
            }
            byte structure = data[offset++];
            layers = 1 + (structure >> 5);
            if ((structure & 0x10) != 0)
            {
                offset += 4 * layers;
            }
            if ((structure & 8) == 0)
            {
                return offset <= data.Length;
            }
            if (offset >= data.Length)
            {
                return false;
            }
            int pictures = data[offset++];
            for (int i = 0; i < pictures; i++)
            {
                if (offset >= data.Length)
                {
                    return false;
                }
                byte group = data[offset++];
                if (i == 0 && (group >> 5) != 0)
                {
                    return false;
                }
                offset += (group >> 2) & 3;
            }
            return offset <= data.Length;
        }
    }
}

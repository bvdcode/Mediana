// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Formats.Video
{
    internal record H264SequenceExtension(int SequenceId, int AuxiliaryFormatId, int BitDepth = 0,
        bool Increment = false, int Opaque = 0, int Transparent = 0)
    {
        public bool HasAuxiliaryPicture => AuxiliaryFormatId != 0;
        public bool UsesNormalizedAlpha => !Increment && Transparent == 0 && Opaque == (1 << BitDepth) - 1;

        public static H264SequenceExtension Parse(ReadOnlySpan<byte> nal)
        {
            H264BitReader bits = H264Nal.Payload(nal, 13);
            int id = bits.ReadUe(31, "seq_parameter_set_id");
            int format = bits.ReadUe();
            H264SequenceExtension result = new(id, format);
            if (format != 0)
            {
                int depth = bits.ReadUe(4, "bit_depth_aux_minus8") + 8;
                bool increment = bits.ReadFlag();
                int opaque = (int)bits.ReadBits(depth + 1);
                int transparent = (int)bits.ReadBits(depth + 1);
                if (increment && !BitOperations.IsPow2(Math.Abs(opaque - transparent)))
                {
                    throw new InvalidDataException("Incremented H.264 alpha endpoints must differ by a power of two.");
                }
                result = new(id, format, depth, increment, opaque, transparent);
            }
            if (!bits.ReadFlag())
            {
                bits.ReadTrailingBits();
            }
            return result;
        }
    }
}

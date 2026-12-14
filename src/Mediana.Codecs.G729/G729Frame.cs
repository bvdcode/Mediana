// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;

namespace Mediana.Codecs.G729
{
    internal readonly record struct G729Frame(int SpectralMode, int SpectralIndex, int SplitIndices,
        bool PitchParityError, G729Subframe First, G729Subframe Second)
    {
        public static G729Frame Read(ReadOnlySpan<byte> payload)
        {
            ulong prefix = BinaryPrimitives.ReadUInt64BigEndian(payload);
            int suffix = BinaryPrimitives.ReadUInt16BigEndian(payload[8..]);
            int firstPitch = (int)(prefix >> 38) & 255;
            int parity = (int)(prefix >> 37) & 1;
            bool parityError = ((BitOperations.PopCount((uint)firstPitch >> 2) + 1) & 1) != parity;
            G729Subframe first = new(firstPitch, (int)(prefix >> 24) & 8191, (int)(prefix >> 20) & 15,
                (int)(prefix >> 13) & 127);
            G729Subframe second = new((int)(prefix >> 8) & 31, (((int)prefix & 255) << 5) | (suffix >> 11),
                (suffix >> 7) & 15, suffix & 127);
            return new((int)(prefix >> 63), (int)(prefix >> 56) & 127, (int)(prefix >> 46) & 1023,
                parityError, first, second);
        }
    }
}

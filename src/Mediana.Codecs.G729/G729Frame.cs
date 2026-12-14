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
            bool parityError = PitchParity(firstPitch) != parity;
            G729Subframe first = new(firstPitch, (int)(prefix >> 24) & 8191, (int)(prefix >> 20) & 15,
                (int)(prefix >> 13) & 127);
            G729Subframe second = new((int)(prefix >> 8) & 31, (((int)prefix & 255) << 5) | (suffix >> 11),
                (suffix >> 7) & 15, suffix & 127);
            return new((int)(prefix >> 63), (int)(prefix >> 56) & 127, (int)(prefix >> 46) & 1023,
                parityError, first, second);
        }

        public void Write(Span<byte> payload)
        {
            ulong prefix = ((ulong)SpectralMode << 63) | ((ulong)SpectralIndex << 56) | ((ulong)SplitIndices << 46) |
                ((ulong)First.Pitch << 38) | ((ulong)PitchParity(First.Pitch) << 37) | ((ulong)First.FixedIndex << 24) |
                ((ulong)First.PulseSigns << 20) | ((ulong)First.GainIndex << 13) | ((ulong)Second.Pitch << 8) |
                (uint)(Second.FixedIndex >> 5);
            int suffix = ((Second.FixedIndex & 31) << 11) | (Second.PulseSigns << 7) | Second.GainIndex;
            BinaryPrimitives.WriteUInt64BigEndian(payload, prefix);
            BinaryPrimitives.WriteUInt16BigEndian(payload[8..], (ushort)suffix);
        }

        private static int PitchParity(int delayCode) => (BitOperations.PopCount((uint)delayCode >> 2) + 1) & 1;
    }
}

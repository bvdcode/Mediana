// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.H264
{
    internal static class H264CabacDecisionTable
    {
        private static readonly ulong[] Decisions = CreateDecisions();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong Read(int packed) => Decisions[packed];

        // A normalized range (256..510) selects group 4..7 in both the byte and nibble views.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int LeastRange(ulong decision, int range) => (byte)(decision >> ((range >> 6) * 8));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int LeastShift(ulong decision, int range) => (int)(decision >> ((range >> 6) * 4)) & 15;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static H264CabacContext Next(ulong decision, int leastMask) => new((byte)(decision >> (leastMask & 8)));

        private static ulong[] CreateDecisions()
        {
            ulong[] decisions = new ulong[128];
            for (int packed = 0; packed < decisions.Length; packed++)
            {
                H264CabacContext context = new((byte)packed);
                // Two transitions, four normalization shifts and four LPS ranges per probability state.
                ulong row = context.NextMostProbable().Packed | ((ulong)context.NextLeastProbable().Packed << 8);
                for (int group = 4; group < 8; group++)
                {
                    uint lps = (uint)H264CabacTables.LpsRange(context.State, group * 64);
                    row |= (ulong)(8 - BitOperations.Log2(lps)) << (group * 4);
                    row |= (ulong)lps << (group * 8);
                }
                decisions[packed] = row;
            }
            return decisions;
        }
    }
}

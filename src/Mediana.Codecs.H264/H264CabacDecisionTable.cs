// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.H264
{
    internal static class H264CabacDecisionTable
    {
        private static readonly uint[] Decisions = CreateDecisions();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint Read(int packed, int range) => Decisions[(packed << 2) | ((range >> 6) & 3)];

        private static uint[] CreateDecisions()
        {
            uint[] decisions = new uint[128 * 4];
            for (int packed = 0; packed < 128; packed++)
            {
                H264CabacContext context = new((byte)packed);
                uint transitions = ((uint)context.NextMostProbable().Packed << 8) | ((uint)context.NextLeastProbable().Packed << 16);
                for (int group = 0; group < 4; group++)
                {
                    int lps = H264CabacTables.LpsRange(context.State, 256 + group * 64);
                    decisions[(packed << 2) | group] = (uint)lps | transitions | ((uint)(8 - BitOperations.Log2((uint)lps)) << 24);
                }
            }
            return decisions;
        }
    }
}

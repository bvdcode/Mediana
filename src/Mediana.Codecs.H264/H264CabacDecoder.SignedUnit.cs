// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.H264
{
    internal partial class H264CabacDecoder
    {
        internal int ReadSignedUnitOrMagnitude(ref H264BitReader bits, ref H264CabacContext context)
        {
            EnsureActive();
            return ReadSignedUnitOrMagnitude(ref bits, ref range, ref distance, ref context);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int ReadSignedUnitOrMagnitude(ref H264BitReader bits, ref int range, ref ulong distance,
            ref H264CabacContext context)
        {
            bool greater = SelectInterval(range, distance, ref context, out int selected, out ulong remaining, out int shift);
            range = selected << shift;
            if (greater)
            {
                distance = remaining << shift;
                RefillIfNeeded(ref bits, range, ref distance);
                return 0;
            }

            // A zero decision is followed by a bypass sign. Resolve both shifts before normalization when the input permits.
            ulong width = (ulong)selected << FractionBits;
            ulong beforeSign = unchecked((remaining << 1) - width);
            if (((beforeSign << shift) & (Fraction - 1)) != 0)
            {
                int signMask = (int)(unchecked((long)(beforeSign - 1)) >> 63);
                distance = unchecked(beforeSign + (width & (ulong)(long)signMask)) << shift;
                return signMask | 1;
            }

            distance = remaining << shift;
            RefillIfNeeded(ref bits, range, ref distance);
            return BypassCore(ref bits, range, ref distance) ? -1 : 1;
        }
    }
}

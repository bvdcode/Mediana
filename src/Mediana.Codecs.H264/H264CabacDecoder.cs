// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.H264
{
    /// <summary>Decodes arithmetic bins under H.264 clauses 9.3.1.2 and 9.3.3.2.</summary>
    /// <remarks>On termination, returns any unread lookahead before the caller resumes reading raw bits.</remarks>
    internal partial class H264CabacDecoder
    {
        private const int FractionBits = 54;
        private const ulong Fraction = 1UL << FractionBits;
        private int range = 510;
        // Distance from the upper end of the interval to the input word with its lookahead marker.
        private ulong distance;
        private bool terminated;

        public H264CabacDecoder(ref H264BitReader bits)
        {
            if (!bits.ByteAligned)
            {
                throw new InvalidDataException("H.264 CABAC must start on a byte boundary.");
            }
            uint initialOffset = bits.ReadBits(9);
            if (initialOffset >= Range)
            {
                throw new InvalidDataException("The initial H.264 CABAC offset is invalid.");
            }
            distance = IntervalWidth - (((ulong)initialOffset << FractionBits) | (Fraction >> 1));
        }

        internal int Range => range;
        internal int Offset => (int)(InputWord >> FractionBits);
        private ulong IntervalWidth => (ulong)range << FractionBits;
        private ulong InputWord => unchecked(IntervalWidth - distance);
        internal int GetBitPosition(ref H264BitReader bits) => bits.BitPosition - (terminated ? 0 : BufferedBitCount);

        private int BufferedBitCount => FractionBits - 1 - BitOperations.TrailingZeroCount(InputWord);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ReadBin(ref H264BitReader bits, ref H264CabacContext context)
        {
            EnsureActive();
            return ReadActiveBin(ref bits, ref range, ref distance, ref context);
        }

        internal void ReadIntraModes(ref H264BitReader bits, ref H264CabacContext predicted, ref H264CabacContext remaining,
            scoped Span<H264IntraModeCode> modes)
        {
            EnsureActive();
            int currentRange = range;
            ulong currentDistance = distance;
            try
            {
                for (int index = 0; index < modes.Length; index++)
                {
                    H264IntraModeCode value = H264IntraModeCode.UsePrediction;
                    if (!ReadActiveBin(ref bits, ref currentRange, ref currentDistance, ref predicted))
                    {
                        int low = ReadActiveBin(ref bits, ref currentRange, ref currentDistance, ref remaining) ? 1 : 0;
                        int middle = ReadActiveBin(ref bits, ref currentRange, ref currentDistance, ref remaining) ? 2 : 0;
                        int high = ReadActiveBin(ref bits, ref currentRange, ref currentDistance, ref remaining) ? 4 : 0;
                        value = new((byte)(low | middle | high));
                    }
                    modes[index] = value;
                }
            }
            finally
            {
                range = currentRange;
                distance = currentDistance;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool ReadActiveBin(ref H264BitReader bits, ref int range, ref ulong distance,
            ref H264CabacContext context)
        {
            bool value = SelectInterval(range, distance, ref context, out int selected, out ulong remaining, out int shift);
            range = selected << shift;
            distance = remaining << shift;
            RefillIfNeeded(ref bits, range, ref distance);
            return value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool SelectInterval(int range, ulong distance, ref H264CabacContext context,
            out int selected, out ulong remaining, out int shift)
        {
            int packed = context.Packed;
            ulong decision = H264CabacDecisionTable.Read(packed);
            int lpsRange = H264CabacDecisionTable.LeastRange(decision, range);
            ulong lpsWidth = (ulong)lpsRange << FractionBits;
            int mpsRange = range - lpsRange;
            long lpsMask = unchecked((long)(distance - 1 - lpsWidth)) >> 63;
            // The normative MPS interval is at least 128, so it needs at most one shift.
            int mpsShift = 1 ^ (mpsRange >> 8);
            int lpsShift = H264CabacDecisionTable.LeastShift(decision, range);
            shift = (mpsShift & ~(int)lpsMask) | (lpsShift & (int)lpsMask);
            context = H264CabacDecisionTable.Next(decision, (int)lpsMask);
            selected = (mpsRange & ~(int)lpsMask) | (lpsRange & (int)lpsMask);
            remaining = distance - (lpsWidth & ~(ulong)lpsMask);
            return ((packed ^ lpsMask) & 1) != 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ReadBypass(ref H264BitReader bits)
        {
            EnsureActive();
            return BypassCore(ref bits, range, ref distance);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool BypassCore(ref H264BitReader bits, int range, ref ulong distance)
        {
            ulong boundary = (ulong)range << FractionBits;
            // The shifted input can cross the interval boundary before the bypass decision.
            ulong shiftedDistance = unchecked((distance << 1) - boundary);
            if ((shiftedDistance & (Fraction - 1)) == 0)
            {
                distance = shiftedDistance;
                Refill(ref bits, range, ref distance);
                shiftedDistance = distance;
            }
            long upperHalfMask = unchecked((long)(shiftedDistance - 1)) >> 63;
            distance = unchecked(shiftedDistance + (boundary & (ulong)upperHalfMask));
            return upperHalfMask != 0;
        }

        public uint ReadBypassBits(ref H264BitReader bits, int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 32);
            EnsureActive();
            uint value = 0;
            for (int index = 0; index < count; index++)
            {
                value = (value << 1) | (BypassCore(ref bits, range, ref distance) ? 1u : 0u);
            }
            return value;
        }

        public bool ReadTermination(ref H264BitReader bits)
        {
            EnsureActive();
            range -= 2;
            distance = unchecked(distance - 2UL * Fraction);
            if (unchecked((long)distance) <= 0)
            {
                bits.ReturnCabacLookahead(BufferedBitCount);
                terminated = true;
                return true;
            }
            if (range < 256)
            {
                Normalize(ref bits);
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Normalize(ref H264BitReader bits)
        {
            int shift = 8 - BitOperations.Log2((uint)range);
            range <<= shift;
            distance <<= shift;
            RefillIfNeeded(ref bits, range, ref distance);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void RefillIfNeeded(ref H264BitReader bits, int range, ref ulong distance)
        {
            if ((distance & (Fraction - 1)) == 0)
            {
                Refill(ref bits, range, ref distance);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Refill(ref H264BitReader bits, int range, ref ulong distance)
        {
            ulong width = (ulong)range << FractionBits;
            ulong inputWord = unchecked(width - distance);
            int marker = BitOperations.TrailingZeroCount(inputWord);
            int required = marker - (FractionBits - 1);
            ulong input = bits.ReadCabacLookahead(required, FractionBits - 1 + required, out int count);
            int start = FractionBits + required - count;
            ulong buffered = (inputWord ^ (1UL << marker)) | (input << start) | (1UL << (start - 1));
            distance = unchecked(width - buffered);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void EnsureActive()
        {
            if (terminated)
            {
                ThrowTerminated();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowTerminated() =>
            throw new InvalidOperationException("The H.264 CABAC decoding process has terminated.");
    }
}

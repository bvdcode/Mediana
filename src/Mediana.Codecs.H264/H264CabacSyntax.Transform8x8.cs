// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.H264
{
    internal partial class H264CabacSyntax<TWriter>
    {
        internal void WriteTransformSize(int address, bool use8x8)
        {
            int left = state.Left(address);
            int top = state.Top(address);
            int context = 399 + (left >= 0 && target.Uses8x8Transform(left) ? 1 : 0)
                + (top >= 0 && target.Uses8x8Transform(top) ? 1 : 0);
            WriteBin(use8x8, context);
            target.Set8x8Transform(address, use8x8);
        }

        internal void WriteLuma8x8(ReadOnlySpan<int> levels)
        {
            if (levels.Length != 64)
            {
                throw new ArgumentException("The 8x8 luma transform requires 64 coefficients.", nameof(levels));
            }
            ulong present = 0;
            for (int index = 0; index < levels.Length; index++)
            {
                int level = levels[index];
                if (level is < short.MinValue or > short.MaxValue)
                {
                    ThrowTransformPrecision();
                }
                if (level != 0)
                {
                    present |= 1UL << index;
                }
            }
            if (present == 0)
            {
                throw new ArgumentException("A coded 8x8 luma block requires a nonzero coefficient.", nameof(levels));
            }
            Span<H264CabacContext> transformContexts = contexts.AsSpan(^H264CabacTransformContexts.Count..);
            ReadOnlySpan<byte> significance = H264CabacResidual.Significant8x8;
            ReadOnlySpan<byte> final = H264CabacResidual.Last8x8;
            int last = BitOperations.Log2(present);
            int explicitCount = Math.Min(last + 1, levels.Length - 1);
            for (int index = 0; index < explicitCount; index++)
            {
                bool coded = (present & (1UL << index)) != 0;
                writer.WriteBin(coded, ref transformContexts[significance[index]]);
                if (coded)
                {
                    writer.WriteBin(index == last, ref transformContexts[15 + final[index]]);
                }
            }

            int ones = 0;
            int larger = 0;
            while (present != 0)
            {
                int index = BitOperations.Log2(present);
                present ^= 1UL << index;
                int signed = levels[index];
                int magnitude = Math.Abs(signed);
                int first = 24 + (larger == 0 ? Math.Min(4, 1 + ones) : 0);
                writer.WriteBin(magnitude > 1, ref transformContexts[first]);
                if (magnitude > 1)
                {
                    WriteMagnitudeSuffix(magnitude, ref transformContexts[29 + Math.Min(4, larger)]);
                    larger++;
                }
                else
                {
                    ones++;
                }
                writer.WriteBypass(signed < 0);
            }
        }
    }
}

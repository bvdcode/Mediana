// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal static partial class H264InverseTransform
    {
        private static bool TryWeightedResidual(ReadOnlySpan<int> scanned, int qp, Span<int> residual,
            int? scaledDc, bool field, ReadOnlySpan<byte> scaling)
        {
            // The product before rounding is bounded by 2^18 * 29 * 255 for every QP.
            int levelLimit = (1 << 18) >> (qp / 6);
            if (!TryReadBlock(scanned, scaledDc, levelLimit, field,
                out Vector128<int> a, out Vector128<int> b, out Vector128<int> c, out Vector128<int> d))
            {
                return false;
            }

            // Matrix weights are stored by row. The first transform consumes columns.
            Vector128<byte> columns = Vector128.Shuffle(Vector128.Create(scaling),
                Vector128.Create((byte)0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15));
            (Vector128<ushort> left, Vector128<ushort> right) = Vector128.Widen(columns);
            ref readonly (Vector128<int> Even, Vector128<int> Odd) scale = ref BlockScales[qp];
            Vector128<int> bias = Vector128.Create(8);
            a = (a * scale.Even * Vector128.WidenLower(left).AsInt32() + bias) >> 4;
            b = (b * scale.Odd * Vector128.WidenUpper(left).AsInt32() + bias) >> 4;
            c = (c * scale.Even * Vector128.WidenLower(right).AsInt32() + bias) >> 4;
            d = (d * scale.Odd * Vector128.WidenUpper(right).AsInt32() + bias) >> 4;

            Inverse4x4(ref a, ref b, ref c, ref d, scaledDc);
            Vector128<int> rounding = Vector128.Create(32);
            ((a + rounding) >> 6).CopyTo(residual);
            ((b + rounding) >> 6).CopyTo(residual[4..]);
            ((c + rounding) >> 6).CopyTo(residual[8..]);
            ((d + rounding) >> 6).CopyTo(residual[12..]);
            return true;
        }
    }
}

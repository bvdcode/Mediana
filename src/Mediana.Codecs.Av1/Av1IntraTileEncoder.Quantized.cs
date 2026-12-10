// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Codecs.Av1
{
    internal ref partial struct Av1IntraTileEncoder
    {
        private const int VerticalMode = 1;
        private const int HorizontalMode = 2;
        private const int ModeMask = 3;
        private const int SkipShift = 2;

        private void WriteQuantizedBlock(int row, int column)
        {
            const int lumaSamples = 64;
            const int chromaSamples = 16;
            int planes = sequence.Monochrome ? 1 : 3;
            int capacity = sequence.Monochrome ? lumaSamples : lumaSamples + 2 * chromaSamples;
            Span<int> coefficients = stackalloc int[capacity];
            Span<byte> prediction = stackalloc byte[capacity];
            int x = column * 4;
            int y = row * 4;
            bool nonzero = PrepareTransform(0, x, y, 8, coefficients[..lumaSamples], prediction[..lumaSamples], out int mode);
            for (int plane = 1; plane < planes; plane++)
            {
                int start = lumaSamples + (plane - 1) * chromaSamples;
                nonzero |= PrepareTransform(plane, x / 2, y / 2, 4, coefficients.Slice(start, chromaSamples),
                    prediction.Slice(start, chromaSamples), out _);
            }

            int columnIndex = column / BlockSide;
            int rowIndex = (row & (SuperblockSide - 1)) / BlockSide;
            ref byte above = ref codingContexts[columnIndex];
            ref byte left = ref codingContexts[sequence.MiColumns / BlockSide + rowIndex];
            byte previousTop = row > 0 ? above : (byte)0;
            byte previousLeft = column > 0 ? left : (byte)0;
            int skipContext = (previousTop >> SkipShift) + (previousLeft >> SkipShift);
            int skip = nonzero ? 0 : 1;
            symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.SkipOffset + skipContext * 3, 3), skip);
            int modeContext = (previousTop & ModeMask) * 5 + (previousLeft & ModeMask);
            symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.IntraModeOffset + modeContext * 14, 14), mode);
            if (mode != DcMode)
            {
                symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.AngleDeltaOffset + (mode - 1) * 8, 8), 3);
            }
            if (!sequence.Monochrome)
            {
                symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.UvModeCflOffset + mode * 15, 15), DcMode);
            }
            above = left = (byte)(mode | (skip << SkipShift));

            WriteQuantizedTransform(0, x, y, 3, mode, skip != 0, coefficients[..lumaSamples], prediction[..lumaSamples]);
            for (int plane = 1; plane < planes; plane++)
            {
                int start = lumaSamples + (plane - 1) * chromaSamples;
                WriteQuantizedTransform(plane, x / 2, y / 2, 2, DcMode, skip != 0, coefficients.Slice(start, chromaSamples),
                    prediction.Slice(start, chromaSamples));
            }
        }

        private bool PrepareTransform(int plane, int x, int y, int side, scoped Span<int> coefficients,
            scoped Span<byte> prediction, out int mode)
        {
            PlaneLayout layout = frame.Planes[plane];
            ReadOnlySpan<byte> samples = frame.Data.Span[layout.Offset..];
            ReadOnlySpan<byte> top = reconstruction.Top(plane, x, side);
            ReadOnlySpan<byte> left = reconstruction.Left(plane, y, side);
            int sum = 0;
            int count = 0;
            for (int index = 0; index < side; index++)
            {
                if (y > 0) { sum += top[index]; }
                if (x > 0) { sum += left[index]; }
            }
            if (y > 0) { count += side; }
            if (x > 0) { count += side; }
            int dc = count == 0 ? 128 : (sum + count / 2) / count;

            for (int dy = 0; dy < side; dy++)
            {
                int sourceRow = Math.Min(y + dy, layout.Height - 1) * layout.Stride;
                for (int dx = 0; dx < side; dx++)
                {
                    coefficients[dy * side + dx] = samples[sourceRow + Math.Min(x + dx, layout.RowBytes - 1)];
                }
            }
            mode = plane == 0 ? ChooseLumaMode(coefficients, side, dc, y > 0 ? top : [], x > 0 ? left : []) : DcMode;
            for (int dy = 0; dy < side; dy++)
            {
                for (int dx = 0; dx < side; dx++)
                {
                    int index = dy * side + dx;
                    int value = mode switch
                    {
                        DcMode => dc,
                        VerticalMode => top[dx],
                        HorizontalMode => left[dy],
                        _ => throw new InvalidOperationException("Unsupported AV1 encoder prediction mode.")
                    };
                    prediction[index] = (byte)value;
                    coefficients[index] -= value;
                }
            }
            Av1ForwardDct.Transform(coefficients, side);
            bool nonzero = false;
            for (int index = 0; index < coefficients.Length; index++)
            {
                int sample = coefficients[index];
                int step = index == 0 ? dcStep : acStep;
                int level = (Math.Abs(sample) + step / 2) / step;
                coefficients[index] = sample < 0 ? -level : level;
                nonzero |= level != 0;
            }
            return nonzero;
        }

        private int ChooseLumaMode(scoped ReadOnlySpan<int> samples, int side, int dc, scoped ReadOnlySpan<byte> top,
            scoped ReadOnlySpan<byte> left)
        {
            int dcError = 0;
            int verticalError = acStep / 2;
            int horizontalError = acStep / 2;
            for (int y = 0; y < side; y++)
            {
                for (int x = 0; x < side; x++)
                {
                    int value = samples[y * side + x];
                    dcError += Math.Abs(value - dc);
                    if (!top.IsEmpty) { verticalError += Math.Abs(value - top[x]); }
                    if (!left.IsEmpty) { horizontalError += Math.Abs(value - left[y]); }
                }
            }
            int mode = DcMode;
            if (!top.IsEmpty && verticalError < dcError)
            {
                mode = VerticalMode;
                dcError = verticalError;
            }
            if (!left.IsEmpty && horizontalError < dcError) { mode = HorizontalMode; }
            return mode;
        }

        private void WriteQuantizedTransform(int plane, int x, int y, int log, int mode, bool skip, scoped Span<int> coefficients,
            scoped ReadOnlySpan<byte> prediction)
        {
            Span<byte> leftContexts = Left(plane);
            ref byte prior = ref leftContexts[(y >> 2) & (leftContexts.Length - 1)];
            ref byte above = ref Above(plane)[x >> 2];
            byte state = skip ? (byte)0 : WriteCoefficients(plane, coefficients, above, prior, log, mode);
            above = prior = state;
            int side = 1 << log;
            if (state != 0)
            {
                coefficients[0] *= dcStep;
                int codedRows = 1;
                for (int index = 1; index < coefficients.Length; index++)
                {
                    int level = coefficients[index];
                    if (level == 0) { continue; }
                    coefficients[index] = level * acStep;
                    codedRows = (index >> log) + 1;
                }
                Av1InverseTransform.Inverse(coefficients, side, side, 0, 8, codedRows);
            }
            Span<byte> top = reconstruction.Top(plane, x, side);
            Span<byte> left = reconstruction.Left(plane, y, side);
            for (int index = 0; index < side; index++)
            {
                int bottom = (side - 1) * side + index;
                int right = index * side + side - 1;
                top[index] = (byte)Math.Clamp(prediction[bottom] + coefficients[bottom], 0, byte.MaxValue);
                left[index] = (byte)Math.Clamp(prediction[right] + coefficients[right], 0, byte.MaxValue);
            }
        }
    }
}

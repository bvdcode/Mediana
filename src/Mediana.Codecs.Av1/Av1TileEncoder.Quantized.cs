// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Codecs.Av1
{
    internal ref partial struct Av1TileEncoder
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
            Span<byte> source = stackalloc byte[capacity];
            Span<byte> prediction = stackalloc byte[capacity];
            int x = column * 4;
            int y = row * 4;
            LoadInputBlock(0, x, y, 8, source[..lumaSamples]);
            int mode = PredictIntra(0, x, y, 8, source[..lumaSamples], prediction[..lumaSamples], out int intraCost);
            Av1InterBlockDecision decision = ChooseInter(row, column, source[..lumaSamples], intraCost);
            if (decision.IsInter)
            {
                Av1MotionCompensation.PredictUnscaled(prediction[..lumaSamples], sequence, referencePixels,
                    0, x, y, 8, 8, decision.Motion);
            }
            bool nonzero = Quantize(8, source[..lumaSamples], prediction[..lumaSamples], coefficients[..lumaSamples]);
            for (int plane = 1; plane < planes; plane++)
            {
                int start = lumaSamples + (plane - 1) * chromaSamples;
                Span<byte> input = source.Slice(start, chromaSamples);
                Span<byte> predicted = prediction.Slice(start, chromaSamples);
                LoadInputBlock(plane, x / 2, y / 2, 4, input);
                if (decision.IsInter)
                {
                    Av1MotionCompensation.PredictUnscaled(predicted, sequence, referencePixels, plane, x / 2, y / 2, 4, 4, decision.Motion);
                }
                else
                {
                    PredictIntra(plane, x / 2, y / 2, 4, input, predicted, out _);
                }
                nonzero |= Quantize(4, input, predicted, coefficients.Slice(start, chromaSamples));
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
            bool interPicture = !referencePixels.IsEmpty;
            if (interPicture) { WriteInterMode(row, column, decision); }
            if (!decision.IsInter)
            {
                WriteIntraMode(interPicture, previousTop, previousLeft, mode);
            }
            above = left = (byte)((decision.IsInter ? DcMode : mode) | (skip << SkipShift));

            WriteQuantizedTransform(0, x, y, 3, mode, skip != 0, decision.IsInter, coefficients[..lumaSamples], prediction[..lumaSamples]);
            for (int plane = 1; plane < planes; plane++)
            {
                int start = lumaSamples + (plane - 1) * chromaSamples;
                WriteQuantizedTransform(plane, x / 2, y / 2, 2, DcMode, skip != 0, decision.IsInter, coefficients.Slice(start, chromaSamples),
                    prediction.Slice(start, chromaSamples));
            }
        }

        private void WriteIntraMode(bool interPicture, byte top, byte left, int mode)
        {
            int context = (top & ModeMask) * 5 + (left & ModeMask);
            int modeOffset = interPicture ? Av1DefaultCdfs.InterIntraModeOffset + 14 : Av1DefaultCdfs.IntraModeOffset + context * 14;
            symbols.WriteSymbol(probabilities.Slice(modeOffset, 14), mode);
            if (mode != DcMode)
            {
                symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.AngleDeltaOffset + (mode - 1) * 8, 8), 3);
            }
            if (!sequence.Monochrome)
            {
                symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.UvModeCflOffset + mode * 15, 15), DcMode);
            }
        }

        private void LoadInputBlock(int plane, int x, int y, int side, scoped Span<byte> block)
        {
            PlaneLayout layout = frame.Planes[plane];
            ReadOnlySpan<byte> samples = frame.Data.Span[layout.Offset..];
            if (x + side <= layout.RowBytes && y + side <= layout.Height)
            {
                for (int dy = 0; dy < side; dy++)
                {
                    samples.Slice((y + dy) * layout.Stride + x, side).CopyTo(block.Slice(dy * side, side));
                }
                return;
            }
            for (int dy = 0; dy < side; dy++)
            {
                int offset = Math.Min(y + dy, layout.Height - 1) * layout.Stride;
                for (int dx = 0; dx < side; dx++)
                {
                    block[dy * side + dx] = samples[offset + Math.Min(x + dx, layout.RowBytes - 1)];
                }
            }
        }

        private int PredictIntra(int plane, int x, int y, int side, scoped ReadOnlySpan<byte> samples,
            scoped Span<byte> prediction, out int cost)
        {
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
            cost = 0;
            int mode = plane == 0 ? ChooseLumaMode(samples, side, dc, y > 0 ? top : [], x > 0 ? left : [], out cost) : DcMode;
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
                }
            }
            return mode;
        }

        private bool Quantize(int side, scoped ReadOnlySpan<byte> source, scoped ReadOnlySpan<byte> prediction, scoped Span<int> coefficients)
        {
            int activity = 0;
            for (int index = 0; index < coefficients.Length; index++)
            {
                int residual = source[index] - prediction[index];
                coefficients[index] = residual;
                activity |= residual;
            }
            if (activity == 0) { return false; }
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

        private int ChooseLumaMode(scoped ReadOnlySpan<byte> samples, int side, int dc, scoped ReadOnlySpan<byte> top,
            scoped ReadOnlySpan<byte> left, out int cost)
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
            if (!left.IsEmpty && horizontalError < dcError)
            {
                mode = HorizontalMode;
                dcError = horizontalError;
            }
            cost = dcError;
            return mode;
        }

        private void WriteQuantizedTransform(int plane, int x, int y, int log, int mode, bool skip, bool inter, scoped Span<int> coefficients,
            scoped ReadOnlySpan<byte> prediction)
        {
            Span<byte> leftContexts = Left(plane);
            ref byte prior = ref leftContexts[(y >> 2) & (leftContexts.Length - 1)];
            ref byte above = ref Above(plane)[x >> 2];
            byte state = skip ? (byte)0 : WriteCoefficients(plane, coefficients, above, prior, log, mode, inter);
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
            if (!reconstructedPixels.IsEmpty)
            {
                int stride = sequence.PlaneStride(plane);
                int offset = sequence.PlaneOffset(plane) + y * stride + x;
                for (int row = 0; row < side; row++)
                {
                    Span<byte> target = reconstructedPixels.Slice(offset + row * stride, side);
                    for (int column = 0; column < side; column++)
                    {
                        int index = row * side + column;
                        target[column] = (byte)Math.Clamp(prediction[index] + coefficients[index], 0, byte.MaxValue);
                    }
                    left[row] = target[^1];
                }
                reconstructedPixels.Slice(offset + (side - 1) * stride, side).CopyTo(top);
                return;
            }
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

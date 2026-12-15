// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mediana.Core.Video;

namespace Mediana.Codecs.Vp8
{
    internal class Vp8FrameEncoder(Vp8PictureLayout layout, int quantizer)
    {
        private readonly int columns = layout.Stride / 16;
        private readonly int rows = layout.SegmentCount / (layout.Stride / 16);
        private readonly int dc = Vp8ProbabilityTables.DcQuantizers[quantizer];
        private readonly int ac = Vp8ProbabilityTables.AcQuantizers[quantizer];

        internal int ScratchBytes => columns * 9 + columns * Unsafe.SizeOf<Vp8Macroblock>();

        internal byte Encode(VideoFrame input, Vp8FrameWriter frame, Span<byte> scratch, Span<byte> current,
            ReadOnlySpan<byte> reference, byte skipProbability, CancellationToken token)
        {
            bool keyFrame = reference.IsEmpty;
            frame.Begin(quantizer, skipProbability);
            scratch.Clear();
            Span<Vp8Macroblock> previous = MemoryMarshal.Cast<byte, Vp8Macroblock>(scratch)[..columns];
            Span<byte> contexts = scratch[^(columns * 9)..];
            Span<byte> left = stackalloc byte[9];
            Span<byte> source = stackalloc byte[Vp8Residual.SampleCount];
            Span<byte> prediction = stackalloc byte[Vp8Residual.SampleCount];
            Span<byte> output = stackalloc byte[Vp8Residual.SampleCount];
            Span<short> levels = stackalloc short[Vp8Residual.LevelCount];
            Span<byte> probabilities = stackalloc byte[4];
            int nonEmpty = 0;
            for (int row = 0; row < rows; row++)
            {
                left.Clear();
                Vp8Macroblock aboveLeft = default;
                Vp8Macroblock neighbor = default;
                for (int column = 0; column < columns; column++)
                {
                    token.ThrowIfCancellationRequested();
                    Vp8Macroblock block = default;
                    Vp8MacroblockPixels.Read(input, column, row, source);
                    int x = column * 16;
                    int y = row * 16;
                    Vp8MotionContext context = default;
                    int best = int.MaxValue;
                    if (!keyFrame)
                    {
                        context = Vp8MotionContext.Create(neighbor, previous[column], aboveLeft, 1, [0, 0], column, row, columns, rows, probabilities);
                        Vp8MotionSearch search = new(source, reference[..layout.LumaBytes], layout.Stride, x, y);
                        block.Motion = search.Find(context, ac);
                        best = search.Cost;
                        block.Reference = 1;
                    }
                    Vp8ChromaMode luma = default;
                    Vp8ChromaMode chroma = default;
                    if (best > ac * 18 && Vp8IntraSearch.Luma(source, current, layout.Stride, x, y, best - ac * 6, prediction, out luma) < best - ac * 6)
                    {
                        block = default;
                        chroma = Vp8MacroblockPixels.SelectChroma(source, current, layout, x, y, prediction);
                    }
                    else
                    {
                        Vp8MacroblockPixels.Predict(reference, layout, x, y, block.Motion, prediction);
                    }

                    bool residual = Vp8Residual.Reconstruct(source, prediction, output, levels, dc, ac);
                    frame.Modes.Write(!residual, skipProbability);
                    if (!keyFrame)
                    {
                        frame.Modes.Write(block.Reference != 0, Vp8FrameWriter.IntraProbability);
                    }
                    if (block.Reference != 0)
                    {
                        Vp8MotionWriter.Write(frame.Modes, block.Motion, context, probabilities);
                    }
                    else
                    {
                        Vp8IntraSearch.WriteLuma(frame.Modes, luma, keyFrame);
                        Vp8IntraSearch.WriteChroma(frame.Modes, chroma, keyFrame);
                    }

                    Span<byte> above = contexts.Slice(column * 9, 9);
                    if (residual)
                    {
                        Vp8Residual.Write(frame.Tokens, levels, above, left);
                        nonEmpty++;
                    }
                    else
                    {
                        left.Clear();
                        above.Clear();
                    }
                    Vp8MacroblockPixels.Store(current, layout, column, row, output);
                    aboveLeft = previous[column];
                    previous[column] = neighbor = block;
                }
            }
            frame.Finish();
            return (byte)Math.Clamp(nonEmpty * 256 / layout.SegmentCount, 1, 255);
        }
    }
}

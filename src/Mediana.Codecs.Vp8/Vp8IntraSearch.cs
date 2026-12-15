// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Vp8
{
    internal static class Vp8IntraSearch
    {
        internal static int Luma(ReadOnlySpan<byte> source, ReadOnlySpan<byte> reconstructed, int stride, int x, int y,
            int best, Span<byte> prediction, out Vp8ChromaMode mode)
        {
            Span<byte> top = stackalloc byte[16];
            Span<byte> left = stackalloc byte[16];
            Span<byte> candidate = stackalloc byte[256];
            byte corner = Vp8ChromaPrediction.Neighbors(reconstructed, stride, x, y, 16, top, left);
            mode = Vp8ChromaMode.Dc;
            for (int index = 0; index < 4; index++)
            {
                Vp8ChromaPrediction.Predict((Vp8ChromaMode)index, top, left, corner, y != 0, x != 0, candidate, 16);
                int cost = BlockDifference.Sum16x16(source, candidate, 16, best);
                if (cost < best)
                {
                    best = cost;
                    mode = (Vp8ChromaMode)index;
                    candidate.CopyTo(prediction);
                }
            }
            return best;
        }

        internal static Vp8ChromaMode Chroma(ReadOnlySpan<byte> source, ReadOnlySpan<byte> top, ReadOnlySpan<byte> left,
            ReadOnlySpan<byte> corners, bool hasTop, bool hasLeft, Span<byte> prediction)
        {
            Span<byte> candidate = stackalloc byte[128];
            int best = int.MaxValue;
            Vp8ChromaMode selected = Vp8ChromaMode.Dc;
            for (int mode = 0; mode < 4; mode++)
            {
                for (int plane = 0; plane < 2; plane++)
                {
                    Vp8ChromaPrediction.Predict((Vp8ChromaMode)mode, top.Slice(plane * 8, 8), left.Slice(plane * 8, 8), corners[plane],
                        hasTop, hasLeft, candidate.Slice(plane * 64, 64));
                }
                int score = 0;
                for (int offset = 0; offset < 128; offset += 16) { score += Vp8IntraPrediction.SquaredError(source[offset..], candidate[offset..]); }
                if (score < best) { best = score; selected = (Vp8ChromaMode)mode; candidate.CopyTo(prediction); }
            }
            return selected;
        }

        internal static void WriteLuma(Vp8BooleanWriter writer, Vp8ChromaMode mode, bool keyFrame)
        {
            ReadOnlySpan<byte> probabilities = keyFrame ? Vp8CodingState.KeyLuma : Vp8CodingState.DefaultLuma;
            if (keyFrame)
            {
                writer.Write(true, probabilities[0]);
                writer.Write(mode is Vp8ChromaMode.Horizontal or Vp8ChromaMode.TrueMotion, probabilities[1]);
                writer.Write(mode is Vp8ChromaMode.Vertical or Vp8ChromaMode.TrueMotion, probabilities[2 + ((int)mode >> 1)]);
                return;
            }
            writer.Write(mode != Vp8ChromaMode.Dc, probabilities[0]);
            switch (mode)
            {
                case Vp8ChromaMode.Dc:
                    break;
                case Vp8ChromaMode.Vertical:
                case Vp8ChromaMode.Horizontal:
                    writer.Write(false, probabilities[1]);
                    writer.Write(mode == Vp8ChromaMode.Horizontal, probabilities[2]);
                    break;
                case Vp8ChromaMode.TrueMotion:
                    writer.Write(true, probabilities[1]);
                    writer.Write(false, probabilities[3]);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }

        internal static void WriteChroma(Vp8BooleanWriter writer, Vp8ChromaMode mode, bool keyFrame)
        {
            ReadOnlySpan<byte> probabilities = keyFrame ? Vp8CodingState.KeyChroma : Vp8CodingState.DefaultChroma;
            switch (mode)
            {
                case Vp8ChromaMode.Dc: writer.Write(false, probabilities[0]); break;
                case Vp8ChromaMode.Vertical: writer.Write(true, probabilities[0]); writer.Write(false, probabilities[1]); break;
                case Vp8ChromaMode.Horizontal: writer.Write(true, probabilities[0]); writer.Write(true, probabilities[1]); writer.Write(false, probabilities[2]); break;
                case Vp8ChromaMode.TrueMotion: writer.Write(true, probabilities[0]); writer.Write(true, probabilities[1]); writer.Write(true, probabilities[2]); break;
                default: throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }

    }
}

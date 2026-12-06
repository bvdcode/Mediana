// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Transforms;

namespace Mediana.Codecs.Mpeg2
{
    internal static class Mpeg2MotionCompensation
    {
        public static void Apply(Span<byte> target, ReadOnlySpan<byte> source, Mpeg2Sequence sequence,
            int macroblock, Mpeg2MotionVector vector, bool average)
        {
            if (source.IsEmpty) { throw new InvalidDataException("An MPEG-2 predicted picture has no reference."); }
            int x = macroblock % sequence.Columns;
            int y = macroblock / sequence.Columns;
            int luma = sequence.LumaBytes;
            int chroma = sequence.ChromaBytes;
            int chromaHeight = sequence.ChromaBlockHeight;
            int chromaVertical = vector.Y / (1 << sequence.ChromaVerticalShift);
            WriteBlock(target[..luma], source[..luma], sequence.LumaStride,
                x * 16, y * 16, 16, 16, vector.X, vector.Y, average);
            WriteBlock(target.Slice(luma, chroma), source.Slice(luma, chroma), sequence.ChromaStride,
                x * 8, y * chromaHeight, 8, chromaHeight, vector.X / 2, chromaVertical, average);
            WriteBlock(target.Slice(luma + chroma, chroma), source.Slice(luma + chroma, chroma), sequence.ChromaStride,
                x * 8, y * chromaHeight, 8, chromaHeight, vector.X / 2, chromaVertical, average);
        }

        private static void WriteBlock(Span<byte> target, ReadOnlySpan<byte> source, int stride,
            int x, int y, int width, int height, int horizontal, int vertical, bool average)
        {
            int left = x + (horizontal >> 1);
            int top = y + (vertical >> 1);
            int halfX = horizontal & 1;
            int halfY = vertical & 1;
            if (left < 0 || top < 0 || left + width + halfX > stride || top + height + halfY > source.Length / stride)
            {
                throw new InvalidDataException("An MPEG-2 motion vector references samples outside its reconstructed picture.");
            }

            int from = top * stride + left;
            int to = y * stride + x;
            HalfSampleMotionCompensation.Predict(target[to..], source[from..], stride,
                width, height, halfX, halfY, roundingBias: 1, average);
        }
    }
}

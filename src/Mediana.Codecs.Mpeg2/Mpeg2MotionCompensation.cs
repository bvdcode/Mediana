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

        public static void ApplyField(Span<byte> target, ReadOnlySpan<byte> source, Mpeg2Sequence sequence,
            int macroblock, Mpeg2MotionVector vector, int targetParity, int referenceParity, bool average)
        {
            int x = macroblock % sequence.Columns * 16;
            int y = macroblock / sequence.Columns * 8;
            ApplyFieldRegion(target, source, sequence, x, y, 8, vector, targetParity, referenceParity, average);
        }

        public static void ApplyFieldRegion(Span<byte> target, ReadOnlySpan<byte> source, Mpeg2Sequence sequence,
            int x, int y, int height, Mpeg2MotionVector vector, int targetParity, int referenceParity, bool average)
        {
            if (source.IsEmpty) { throw new InvalidDataException("An MPEG-2 predicted picture has no reference."); }
            int luma = sequence.LumaBytes;
            int chroma = sequence.ChromaBytes;
            int lumaStride = sequence.LumaStride;
            int chromaStride = sequence.ChromaStride;
            int chromaHeight = height >> sequence.ChromaVerticalShift;
            int chromaY = y >> sequence.ChromaVerticalShift;
            int chromaVertical = vector.Y / (1 << sequence.ChromaVerticalShift);
            int targetChromaRow = targetParity * chromaStride;
            int referenceChromaRow = referenceParity * chromaStride;
            WriteBlock(target[(targetParity * lumaStride)..luma], source[(referenceParity * lumaStride)..luma], lumaStride,
                x, y, 16, height, vector.X, vector.Y, average, rowStep: 2);
            WriteBlock(target[(luma + targetChromaRow)..(luma + chroma)], source[(luma + referenceChromaRow)..(luma + chroma)], chromaStride,
                x / 2, chromaY, 8, chromaHeight, vector.X / 2, chromaVertical, average, rowStep: 2);
            WriteBlock(target[(luma + chroma + targetChromaRow)..], source[(luma + chroma + referenceChromaRow)..], chromaStride,
                x / 2, chromaY, 8, chromaHeight, vector.X / 2, chromaVertical, average, rowStep: 2);
        }

        private static void WriteBlock(Span<byte> target, ReadOnlySpan<byte> source, int stride,
            int x, int y, int width, int height, int horizontal, int vertical, bool average, int rowStep = 1)
        {
            int left = x + (horizontal >> 1);
            int top = y + (vertical >> 1);
            int halfX = horizontal & 1;
            int halfY = vertical & 1;
            int rowStride = stride * rowStep;
            int sourceRows = 1 + (source.Length - 1) / rowStride;
            if (left < 0 || top < 0 || left + width + halfX > stride || top + height + halfY > sourceRows)
            {
                throw new InvalidDataException("An MPEG-2 motion vector references samples outside its reconstructed picture.");
            }

            int from = top * rowStride + left;
            int to = y * rowStride + x;
            HalfSampleMotionCompensation.Predict(target[to..], source[from..], rowStride,
                width, height, halfX, halfY, roundingBias: 1, average);
        }
    }
}

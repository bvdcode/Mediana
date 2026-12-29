// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Vp8
{
    internal static class Vp8MotionReader
    {
        private static ReadOnlySpan<sbyte> ReferenceTree => [0, 2, -1, 4, -2, 6, -3, -4];
        private static ReadOnlySpan<byte> SubContexts => [147, 136, 18, 106, 145, 1, 179, 121, 1, 223, 1, 34, 208, 1, 1];
        private static ReadOnlySpan<sbyte> PartitionTree => [-3, 2, -2, 4, 0, -1];
        private static ReadOnlySpan<byte> PartitionProbabilities => [110, 111, 150];
        private static ReadOnlySpan<sbyte> SubblockTree => [0, 2, -1, 4, -2, -3];
        private static ReadOnlySpan<sbyte> MagnitudeTree => [2, 8, 4, 6, 0, -1, -2, -3, 10, 12, -4, -5, -6, -7];
        private static ReadOnlySpan<byte> SplitOffsets =>
        [0,1,2,3,4,5,6,7, 8,9,10,11,12,13,14,15,
         0,1,4,5,8,9,12,13, 2,3,6,7,10,11,14,15,
         0,1,4,5, 2,3,6,7, 8,9,12,13, 10,11,14,15,
         0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

        internal static void Read(Vp8FrameHeader header, ref Vp8Macroblock current, in Vp8Macroblock left,
            in Vp8Macroblock above, in Vp8Macroblock aboveLeft, int column, int row, int columns, int rows)
        {
            Vp8BooleanReader control = header.Control;
            current.Reference = control.Read(header.LastProbability) ? 2 + (control.Read(header.GoldenProbability) ? 1 : 0) : 1;
            Span<byte> probabilities = stackalloc byte[4];
            Vp8MotionContext context = Vp8MotionContext.Create(left, above, aboveLeft, current.Reference, header.SignBias,
                column, row, columns, rows, probabilities);
            current.Mode = control.Tree(ReferenceTree, probabilities);
            switch (current.Mode)
            {
                case 0: current.Motion = default; break;
                case 1: current.Motion = context.Nearest; break;
                case 2: current.Motion = context.Near; break;
                case 3: current.Motion = ReadVector(control, header.MotionProbabilities).Add(context.Best); break;
                case 4: ReadSplit(header, ref current, left, above, context.Best); current.Motion = current.Blocks[15]; break;
                default: throw new InvalidDataException("Invalid VP8 inter prediction mode.");
            }
        }

        private static void ReadSplit(Vp8FrameHeader header, ref Vp8Macroblock current, in Vp8Macroblock left,
            in Vp8Macroblock above, Vp8MotionVector best)
        {
            int partition = header.Control.Tree(PartitionTree, PartitionProbabilities);
            int count = partition switch { 0 or 1 => 2, 2 => 4, 3 => 16, _ => throw new InvalidDataException("Invalid VP8 motion partition.") };
            int groupSize = partition switch { 0 or 1 => 8, 2 => 4, 3 => 1, _ => throw new InvalidDataException("Invalid VP8 motion partition.") };
            ReadOnlySpan<byte> offsets = SplitOffsets.Slice(partition switch { 0 => 0, 1 => 16, 2 => 32, 3 => 48, _ => throw new InvalidDataException("Invalid VP8 motion partition.") });
            for (int group = 0; group < count; group++)
            {
                ReadOnlySpan<byte> groupOffsets = offsets.Slice(group * groupSize, groupSize);
                int first = groupOffsets[0];
                Vp8MotionVector l = (first & 3) != 0 ? current.Blocks[first - 1] : Vp8MotionContext.IsSplit(left) != 0 ? left.Blocks[first + 3] : left.Motion;
                Vp8MotionVector a = first >= 4 ? current.Blocks[first - 4] : Vp8MotionContext.IsSplit(above) != 0 ? above.Blocks[first + 12] : above.Motion;
                int context = l == a ? l == default ? 4 : 3 : a == default ? 2 : l == default ? 1 : 0;
                int mode = header.Control.Tree(SubblockTree, SubContexts.Slice(context * 3, 3));
                Vp8MotionVector motion = mode switch
                {
                    0 => l,
                    1 => a,
                    2 => default,
                    3 => ReadVector(header.Control, header.MotionProbabilities).Add(best),
                    _ => throw new InvalidDataException("Invalid VP8 subblock motion mode.")
                };
                for (int index = 0; index < groupOffsets.Length; index++)
                {
                    current.Blocks[groupOffsets[index]] = motion;
                }
            }
        }

        private static Vp8MotionVector ReadVector(Vp8BooleanReader control, ReadOnlySpan<byte> probabilities)
        {
            int y = Component(control, probabilities[..19]), x = Component(control, probabilities[19..]);
            return new(x, y);
        }

        private static int Component(Vp8BooleanReader control, ReadOnlySpan<byte> probabilities)
        {
            int magnitude = 0;
            if (control.Read(probabilities[0]))
            {
                for (int bit = 0; bit < 3; bit++) { if (control.Read(probabilities[9 + bit])) { magnitude |= 1 << bit; } }
                for (int bit = 9; bit > 3; bit--) { if (control.Read(probabilities[9 + bit])) { magnitude |= 1 << bit; } }
                if ((magnitude & 0xfff0) == 0 || control.Read(probabilities[12])) { magnitude |= 8; }
            }
            else { magnitude = control.Tree(MagnitudeTree, probabilities[2..9]); }
            if (magnitude != 0 && control.Read(probabilities[1])) { magnitude = -magnitude; }
            return magnitude * 2;
        }
    }
}

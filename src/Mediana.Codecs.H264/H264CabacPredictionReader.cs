// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Codecs.H264
{
    internal class H264CabacPredictionReader(H264CabacReader reader, H264Picture target, MediaBufferAllocator allocator)
        : IH264PredictionReader, IDisposable
    {
        private readonly H264CabacPredictionWindow window = new(target.Width, target.Height, target.HasBidirectionalMotion,
            allocator, target.Layout.MacroblockAdaptiveFrameField);

        public void BeginMacroblock(int address) => window.BeginMacroblock(address);

        public int ReadSubType(ref H264BitReader bits, H264SliceKind kind) => kind switch
        {
            H264SliceKind.P => H264CabacMacroblockSyntax.ReadSubType(ref bits, reader),
            H264SliceKind.B => H264CabacMacroblockSyntax.ReadBidirectionalSubType(ref bits, reader),
            H264SliceKind.I or H264SliceKind.Sp or H264SliceKind.Si => throw new InvalidDataException("The slice has no supported inter sub-macroblock syntax."),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        public int ReadReference(ref H264BitReader bits, H264ReferenceList list, int x, int y, int width, int height, int maximum)
        {
            int context = ReferenceCondition(list, x, y, x - 1, y) + 2 * ReferenceCondition(list, x, y, x, y - 1);
            int reference = H264CabacMacroblockSyntax.ReadReference(ref bits, reader, context, maximum);
            if (target.HasBidirectionalMotion && reference > 0)
            {
                Span<byte> conditions = window.ReferenceContextIndices(list);
                for (int row = y; row < y + height; row += 4)
                {
                    conditions.Slice(window.BlockIndex(x, row), width / 4).Fill((byte)reference);
                }
            }
            return reference;
        }

        public (int X, int Y) ReadMotionDifference(ref H264BitReader bits, H264ReferenceList list, int x, int y, int width, int height)
        {
            Span<short> motionX = window.MotionX(list);
            Span<short> motionY = window.MotionY(list);
            (int leftX, int leftY) = DifferencesAt(x, y, x - 1, y, motionX, motionY);
            (int topX, int topY) = DifferencesAt(x, y, x, y - 1, motionX, motionY);
            int dx = H264CabacMacroblockSyntax.ReadMotionDifference(ref bits, reader, false, leftX + topX);
            int dy = H264CabacMacroblockSyntax.ReadMotionDifference(ref bits, reader, true, leftY + topY);
            for (int row = y; row < y + height; row += 4)
            {
                int start = window.BlockIndex(x, row);
                motionX.Slice(start, width / 4).Fill((short)dx);
                motionY.Slice(start, width / 4).Fill((short)dy);
            }
            return (dx, dy);
        }

        private (int X, int Y) DifferencesAt(int currentX, int currentY, int x, int y,
            ReadOnlySpan<short> motionX, ReadOnlySpan<short> motionY)
        {
            H264MotionLocation neighbour = target.LocateMotion(currentX, currentY, x, y);
            if (!neighbour.Available)
            {
                return (0, 0);
            }
            int index = window.BlockIndex(neighbour.X, neighbour.Y);
            return (Math.Abs((int)motionX[index]), neighbour.ScaleVertical(Math.Abs((int)motionY[index])));
        }

        private int ReferenceCondition(H264ReferenceList list, int currentX, int currentY, int x, int y)
        {
            H264MotionLocation neighbour = target.LocateMotion(currentX, currentY, x, y);
            if (!neighbour.Available)
            {
                return 0;
            }
            int threshold = !neighbour.CurrentField && neighbour.NeighbourField ? 1 : 0;
            if (target.HasBidirectionalMotion)
            {
                int index = window.BlockIndex(neighbour.X, neighbour.Y);
                return window.ReferenceContextIndices(list)[index] > threshold ? 1 : 0;
            }
            byte reference = target.ReferenceIndices(list)[target.BlockIndex(0, neighbour.X, neighbour.Y)];
            return reference != byte.MaxValue && reference > threshold ? 1 : 0;
        }

        public void Dispose() => window.Dispose();
    }
}

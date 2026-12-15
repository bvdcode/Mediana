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

        public int ReadReference(ref H264BitReader bits, H264ReferenceList list, scoped in H264MotionRegion region, int maximum)
        {
            int context = ReferenceCondition(list, region.Left) + 2 * ReferenceCondition(list, region.Top);
            int reference = H264CabacMacroblockSyntax.ReadReference(ref bits, reader, context, maximum);
            if (target.HasBidirectionalMotion && reference > 0)
            {
                Span<byte> conditions = window.ReferenceContextIndices(list);
                for (int row = region.Y; row < region.Y + region.Height; row += 4)
                {
                    conditions.Slice(window.BlockIndex(region.X, row), region.Width / 4).Fill((byte)reference);
                }
            }
            return reference;
        }

        public (int X, int Y) ReadMotionDifference(ref H264BitReader bits, H264ReferenceList list, scoped in H264MotionRegion region)
        {
            Span<short> motionX = window.MotionX(list);
            Span<short> motionY = window.MotionY(list);
            (int leftX, int leftY) = DifferencesAt(region.Left, motionX, motionY);
            (int topX, int topY) = DifferencesAt(region.Top, motionX, motionY);
            int dx = H264CabacMacroblockSyntax.ReadMotionDifference(ref bits, reader, false, leftX + topX);
            int dy = H264CabacMacroblockSyntax.ReadMotionDifference(ref bits, reader, true, leftY + topY);
            for (int row = region.Y; row < region.Y + region.Height; row += 4)
            {
                int start = window.BlockIndex(region.X, row);
                motionX.Slice(start, region.Width / 4).Fill((short)dx);
                motionY.Slice(start, region.Width / 4).Fill((short)dy);
            }
            return (dx, dy);
        }

        private (int X, int Y) DifferencesAt(H264MotionLocation neighbour,
            ReadOnlySpan<short> motionX, ReadOnlySpan<short> motionY)
        {
            if (!neighbour.Available)
            {
                return (0, 0);
            }
            int index = window.BlockIndex(neighbour.X, neighbour.Y);
            return (Math.Abs((int)motionX[index]), neighbour.ScaleVertical(Math.Abs((int)motionY[index])));
        }

        private int ReferenceCondition(H264ReferenceList list, H264MotionLocation neighbour)
        {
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

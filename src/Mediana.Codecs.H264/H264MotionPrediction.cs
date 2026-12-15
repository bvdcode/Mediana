// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264MotionPrediction
    {
        public static (int X, int Y) Predict(H264Picture picture, H264ReferenceList list,
            int x, int y, int width, int height, int reference, int partition)
        {
            H264MotionRegion region = H264MotionRegion.Locate(picture, x, y, width, height);
            return Predict(picture, list, region, reference, partition);
        }

        internal static (int X, int Y) Predict(H264Picture picture, H264ReferenceList list,
            scoped in H264MotionRegion region, int reference, int partition)
        {
            H264MotionSample a = picture.NeighbourMotionAt(list, region.Left);
            H264MotionSample b = picture.NeighbourMotionAt(list, region.Top);
            H264MotionSample c = TopRight(picture, list, region.X, region.Y, region.Width);
            return Predict(a, b, c, region.Width, region.Height, reference, partition);
        }

        public static H264DirectMotion SpatialDirect(H264Picture picture, int x, int y)
        {
            (H264MotionSample a0, H264MotionSample a1) = picture.NeighbourMotionPair(x, y, x - 1, y);
            (H264MotionSample b0, H264MotionSample b1) = picture.NeighbourMotionPair(x, y, x, y - 1);
            (H264MotionSample c0, H264MotionSample c1) = picture.NeighbourMotionPair(x, y, x + 16, y - 1);
            if (!c0.Available)
            {
                (c0, c1) = picture.NeighbourMotionPair(x, y, x - 1, y - 1);
            }
            H264PartitionMotion past = SpatialDirect(a0, b0, c0);
            H264PartitionMotion future = SpatialDirect(a1, b1, c1);
            if (past.ReferenceIndex < 0 && future.ReferenceIndex < 0)
            {
                past = future = new(0, 0, 0);
            }
            return new(past, future);
        }

        private static H264PartitionMotion SpatialDirect(H264MotionSample a, H264MotionSample b, H264MotionSample c)
        {
            int reference = MinimumReference(a.ReferenceIndex, MinimumReference(b.ReferenceIndex, c.ReferenceIndex));
            if (reference < 0)
            {
                return H264PartitionMotion.None;
            }
            (int dx, int dy) = Predict(a, b, c, 16, 16, reference, 0);
            return new H264PartitionMotion(reference, dx, dy);
        }

        private static int MinimumReference(int first, int second) =>
            first >= 0 && second >= 0 ? Math.Min(first, second) : Math.Max(first, second);

        private static H264MotionSample TopRight(H264Picture picture, H264ReferenceList list, int x, int y, int width)
        {
            H264MotionSample sample = picture.NeighbourMotionAt(list, x, y, x + width, y - 1);
            return sample.Available ? sample : picture.NeighbourMotionAt(list, x, y, x - 1, y - 1);
        }

        private static (int X, int Y) Predict(H264MotionSample a, H264MotionSample b, H264MotionSample c,
            int width, int height, int reference, int partition)
        {
            if (width == 16 && height == 8)
            {
                if (partition == 0 && b.ReferenceIndex == reference)
                {
                    return (b.X, b.Y);
                }
                if (partition == 1 && a.ReferenceIndex == reference)
                {
                    return (a.X, a.Y);
                }
            }
            if (width == 8 && height == 16)
            {
                if (partition == 0 && a.ReferenceIndex == reference)
                {
                    return (a.X, a.Y);
                }
                if (partition == 1 && c.ReferenceIndex == reference)
                {
                    return (c.X, c.Y);
                }
            }
            if (!b.Available && !c.Available && a.Available)
            {
                b = a;
                c = a;
            }
            int matches = (a.ReferenceIndex == reference ? 1 : 0) + (b.ReferenceIndex == reference ? 1 : 0) + (c.ReferenceIndex == reference ? 1 : 0);
            if (matches == 1)
            {
                H264MotionSample selected = a.ReferenceIndex == reference ? a : b.ReferenceIndex == reference ? b : c;
                return (selected.X, selected.Y);
            }
            return (Median(a.X, b.X, c.X), Median(a.Y, b.Y, c.Y));
        }

        internal static ((int X, int Y) Predicted, (int X, int Y) Skip) ReadMacroblock(
            scoped H264RasterMotion raster, int x, int y)
        {
            H264MotionSample a = raster.At(x - 1, y);
            H264MotionSample b = raster.At(x, y - 1);
            H264MotionSample c = raster.At(x + 16, y - 1);
            if (!c.Available)
            {
                c = raster.At(x - 1, y - 1);
            }
            (int X, int Y) predicted = Predict(a, b, c, 16, 16, 0, 0);
            bool skipAtOrigin = ForcesZeroSkip(a) || ForcesZeroSkip(b);
            return (predicted, skipAtOrigin ? (0, 0) : predicted);
        }

        public static (int X, int Y) Skip(H264Picture picture, int x, int y)
        {
            H264MotionSample a = picture.NeighbourMotionAt(H264ReferenceList.L0, x, y, x - 1, y);
            if (ForcesZeroSkip(a))
            {
                return (0, 0);
            }
            H264MotionSample b = picture.NeighbourMotionAt(H264ReferenceList.L0, x, y, x, y - 1);
            if (ForcesZeroSkip(b))
            {
                return (0, 0);
            }
            if (a.ReferenceIndex == 0 && b.ReferenceIndex == 0 && a.X == b.X && a.Y == b.Y)
            {
                return (a.X, a.Y);
            }
            return Predict(a, b, TopRight(picture, H264ReferenceList.L0, x, y, 16), 16, 16, 0, 0);
        }

        private static bool ForcesZeroSkip(H264MotionSample sample) =>
            !sample.Available || (sample.ReferenceIndex == 0 && sample.X == 0 && sample.Y == 0);

        private static int Median(int a, int b, int c) => Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));
    }
}

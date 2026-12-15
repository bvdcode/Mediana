// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal readonly record struct H264MotionRegion(int X, int Y, int Width, int Height,
        H264MotionLocation Left, H264MotionLocation Top)
    {
        public static H264MotionRegion Locate(H264Picture picture, int x, int y, int width, int height) =>
            new(x, y, width, height, picture.LocateMotion(x, y, x - 1, y), picture.LocateMotion(x, y, x, y - 1));

        public int Subdivide(H264Picture picture, int width, int height, Span<H264MotionRegion> regions)
        {
            if (width == Width && height == Height)
            {
                regions[0] = this;
                return 1;
            }
            int count = 0;
            for (int row = 0; row < Height; row += height)
            {
                for (int column = 0; column < Width; column += width)
                {
                    regions[count] = count == 0
                        ? this with { Width = width, Height = height }
                        : Locate(picture, X + column, Y + row, width, height);
                    count++;
                }
            }
            return count;
        }

        internal H264PartitionMotion ReadMotion<TReader>(ref H264BitReader bits, TReader reader,
            H264Picture picture, H264ReferenceList list, int reference, int partition)
            where TReader : IH264PredictionReader
        {
            if (reference < 0)
            {
                return H264PartitionMotion.None;
            }
            return Resolve(picture, list, reference, partition, reader.ReadMotionDifference(ref bits, list, this));
        }

        internal H264PartitionMotion Resolve(H264Picture picture, H264ReferenceList list, int reference,
            int partition, (int X, int Y) difference)
        {
            if (reference < 0)
            {
                return H264PartitionMotion.None;
            }
            (int px, int py) = H264MotionPrediction.Predict(picture, list, this, reference, partition);
            return new(reference, px + difference.X, py + difference.Y);
        }
    }
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal readonly record struct H264MotionLocation(int X, int Y, bool CurrentField, bool NeighbourField)
    {
        internal static H264MotionLocation Unavailable => new(-1, -1, false, false);

        internal bool Available => X >= 0;

        internal int ScaleVertical(int value) => (CurrentField, NeighbourField) switch
        {
            (true, false) => value / 2,
            (false, true) => value * 2,
            (true, true) or (false, false) => value
        };

        internal H264MotionSample Scale(H264MotionSample sample)
        {
            if (sample.ReferenceIndex < 0 || CurrentField == NeighbourField)
            {
                return sample;
            }
            int reference = CurrentField ? sample.ReferenceIndex * 2 : sample.ReferenceIndex / 2;
            return new(true, reference, sample.X, ScaleVertical(sample.Y));
        }
    }
}

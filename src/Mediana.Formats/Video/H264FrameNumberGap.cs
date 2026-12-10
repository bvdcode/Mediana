// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    internal readonly record struct H264FrameNumberGap(int FirstFrameNumber, int Count, long FirstFrameOffset)
    {
        public long FrameOffset(int frameNumber, int maximumFrameNumber) =>
            FirstFrameOffset + (frameNumber < FirstFrameNumber ? maximumFrameNumber : 0);

        public (int FrameNumber, H264PictureOrder Order) PictureAt(int index, H264SequenceParameterSet sequence)
        {
            int maximum = 1 << sequence.FrameNumberBits;
            int number = (FirstFrameNumber + index) % maximum;
            H264PictureOrder order = H264PictureOrderState.InferNonExistingOrder(sequence, FrameOffset(number, maximum) + number);
            return (number, order);
        }
    }
}

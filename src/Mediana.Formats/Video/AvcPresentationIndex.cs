// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    /// <summary>Validates every picture in display order and reports only non-identity slot mappings.</summary>
    internal class AvcPresentationIndex(Action<long, long> remap)
    {
        private readonly PriorityQueue<long, int> pending = new();
        private int? previousOrder;
        private long presentationIndex;

        private H264PictureOrderState order = new();
        private H264SequenceParameterSet? limitedSequence;
        private int reorderFrames;

        public void Add(long index, in H264SliceTiming picture)
        {
            if (picture.IsIdr || picture.ResetsReferences)
            {
                if (picture.IsIdr && picture.NoOutputOfPriorPictures && pending.Count != 0)
                {
                    throw new NotSupportedException("The AVC stream suppresses pictures from its preceding sequence.");
                }
                Complete();
                previousOrder = null;
            }
            order = order.Advance(picture, out _);
            if (limitedSequence != picture.Sequence)
            {
                limitedSequence = picture.Sequence;
                reorderFrames = H264PictureBufferLimits.Read(limitedSequence).ReorderFrames;
            }
            if (reorderFrames == 0 && pending.Count == 0)
            {
                Present(index, order.Current.Value);
                return;
            }
            pending.Enqueue(index, order.Current.Value);
            while (pending.Count > reorderFrames) { PublishNext(); }
        }

        public void Complete()
        {
            while (pending.Count > 0) { PublishNext(); }
        }

        private void PublishNext()
        {
            if (!pending.TryDequeue(out long index, out int order))
            {
                throw new InvalidOperationException("An AVC presentation slot has no pending picture.");
            }
            Present(index, order);
        }

        private void Present(long index, int order)
        {
            if (previousOrder is int previous && order <= previous)
            {
                throw new InvalidDataException("The AVC picture order disagrees with the declared reorder depth.");
            }
            previousOrder = order;
            if (index != presentationIndex)
            {
                remap(index, presentationIndex);
            }
            presentationIndex++;
        }
    }
}

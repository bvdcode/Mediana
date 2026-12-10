// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Codecs.Vp8
{
    internal class Vp8PictureDecoder(MediaBufferAllocator allocator)
    {
        private readonly Vp8CodingState state = new();
        private readonly Vp8ReferencePictures references = new();
        private WritableMediaBuffer? segmentMap;
        private Vp8PictureLayout layout;

        public MediaBuffer Decode(ReadOnlyMemory<byte> data, Vp8UncompressedHeader tag, Vp8PictureLayout expectedLayout,
            CancellationToken token, ReadOnlySpan<byte> appendedAlpha = default)
        {
            if (tag.KeyFrame)
            {
                if (tag.Width != expectedLayout.Width || tag.Height != expectedLayout.Height)
                {
                    throw new InvalidDataException("The VP8 picture dimensions differ between the color and alpha layers.");
                }
                references.Dispose();
                segmentMap?.Dispose();
                segmentMap = null;
                layout = expectedLayout;
                segmentMap = allocator.Allocate(layout.SegmentCount);
            }
            if (segmentMap is null)
            {
                throw new InvalidDataException("VP8 decoding requires an opening keyframe for each coded layer.");
            }
            if (layout != expectedLayout)
            {
                throw new InvalidDataException("A VP8 layer changed dimensions without a keyframe.");
            }
            Vp8FrameHeader header = new(data, state, token);
            int colorBytes = layout.ColorBytes;
            using WritableMediaBuffer writable = allocator.Allocate(checked(colorBytes + appendedAlpha.Length));
            using (MediaBufferWorkspace workspace = new(allocator))
            {
                Vp8ImageDecoder.Decode(header, writable.Span[..colorBytes], layout.Width, layout.Height, workspace,
                    segmentMap.Span, references.GetMemory(), token);
            }
            appendedAlpha.CopyTo(writable.Span[colorBytes..]);
            MediaBuffer picture = writable.Publish();
            bool succeeded = false;
            try
            {
                references.Update(header, picture);
                succeeded = true;
                return picture;
            }
            finally
            {
                if (!succeeded)
                {
                    picture.Dispose();
                }
            }
        }

        public void Reset()
        {
            references.Dispose();
            segmentMap?.Dispose();
            segmentMap = null;
            state.Reset();
        }
    }
}

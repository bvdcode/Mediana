// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Codecs.H264
{
    internal class H264ColourPlaneDecoder(MediaBufferAllocator allocator, H264DecoderOptions options) : IDisposable
    {
        private readonly H264ReferenceBuffer cbReferences = new();
        private readonly H264ReferenceBuffer crReferences = new();
        private H264Picture? cb;
        private H264Picture? cr;

        public bool Decode(H264Picture owner, H264ColourPlaneSlices planes, H264PictureOrder order,
            H264FrameNumberGap gap, CancellationToken cancellationToken)
        {
            bool recovered = false;
            cb = DecodePlane(planes.Cb, cbReferences);
            cr = DecodePlane(planes.Cr, crReferences);
            return recovered;

            H264Picture DecodePlane(IReadOnlyList<H264SliceRegion> slices, H264ReferenceBuffer references)
            {
                H264SliceHeader first = slices[0].Header;
                if (gap.Count != 0)
                {
                    references.AddNonExistingFrames(first, gap, cancellationToken);
                }
                H264Picture result = H264MultiSliceDecoder.Decode(slices, references, order, allocator,
                    options.ValidationMode.AllowsRecovery(), cancellationToken, out bool padding,
                    borrowedLuma: owner.BorrowColourDestination(first.ColourPlaneId));
                recovered |= padding;
                return result;
            }
        }

        public void Store(H264Picture owner, H264ColourPlaneSlices planes, H264PictureOrder order)
        {
            using MediaBuffer pixels = owner.PublishPixels();
            int planeBytes = checked(owner.Width * owner.Height * owner.SampleBytes);
            StorePlane(ref cb, planes.Cb[0].Header, cbReferences);
            StorePlane(ref cr, planes.Cr[0].Header, crReferences);

            void StorePlane(ref H264Picture? picture, H264SliceHeader header, H264ReferenceBuffer references)
            {
                H264Picture decoded = picture ?? throw new InvalidOperationException("An H.264 colour plane was not decoded.");
                using MediaBuffer lease = pixels.Slice(checked(header.ColourPlaneId * planeBytes), planeBytes);
                decoded.RetainBorrowedLuma(lease);
                references.Store(decoded, header, order);
                picture = null;
            }
        }

        public void Dispose()
        {
            cb?.Dispose();
            cr?.Dispose();
            cb = null;
            cr = null;
            cbReferences.Dispose();
            crReferences.Dispose();
        }
    }
}

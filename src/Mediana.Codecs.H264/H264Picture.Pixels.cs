// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Core.Memory;

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        private WritableMediaBuffer? writablePixels;
        private MediaBuffer? publishedPixels;
        private Memory<byte> lumaPixels;
        private Memory<byte> firstChromaPixels;
        private Memory<byte> secondChromaPixels;
        private Memory<byte> alphaPixels;

        internal int AlphaOffset => lumaPixels.Length + firstChromaPixels.Length + secondChromaPixels.Length;

        internal Memory<byte> BorrowColourDestination(int plane)
        {
            if (writablePixels is null || !Sequence.SeparateColourPlane || plane is not (1 or 2))
            {
                throw new InvalidOperationException("The H.264 picture has no such writable separate plane.");
            }
            return GetPlane(plane);
        }

        internal Memory<byte> BorrowAlphaDestination() => writablePixels is not null && !alphaPixels.IsEmpty
            ? alphaPixels : throw new InvalidOperationException("The H.264 picture has no writable alpha plane.");

        internal void RetainBorrowedLuma(MediaBuffer owner)
        {
            if (writablePixels is not null || publishedPixels is not null || lumaPixels.IsEmpty ||
                !owner.Memory.Equals(lumaPixels))
            {
                throw new InvalidOperationException("The lease does not own the borrowed H.264 luma plane.");
            }
            publishedPixels = owner.Retain();
        }

        public Span<byte> Plane(int index)
        {
            EnsurePixelsAvailable();
            if (publishedPixels is not null)
            {
                throw new InvalidOperationException("Published H.264 picture pixels cannot be modified.");
            }
            return GetPlane(index).Span;
        }

        public ReadOnlySpan<byte> ReadPlane(int index)
        {
            EnsurePixelsAvailable();
            return GetPlane(index).Span;
        }

        public MediaBuffer PublishPixels()
        {
            EnsurePixelsAvailable();
            if (publishedPixels is null)
            {
                publishedPixels = (writablePixels ?? throw new InvalidOperationException("Borrowed H.264 luma is published through its owner.")).Publish();
                writablePixels = null;
            }
            return publishedPixels.Retain();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void EnsurePixelsAvailable()
        {
            if (lumaPixels.IsEmpty)
            {
                ObjectDisposedException.ThrowIf(metadata.IsEmpty, this);
                throw new InvalidOperationException("The H.264 syntax workspace has no reconstructed pixels.");
            }
        }

        private Memory<byte> GetPlane(int index) => index switch
        {
            0 => lumaPixels,
            1 => firstChromaPixels,
            2 => secondChromaPixels,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
    }
}

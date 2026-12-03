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

        public Span<byte> Plane(int index)
        {
            EnsurePixelsAvailable();
            if (writablePixels is null)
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
                publishedPixels = writablePixels!.Publish();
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

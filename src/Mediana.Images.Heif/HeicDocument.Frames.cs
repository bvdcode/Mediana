// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Images.Heif.Container;

namespace Mediana.Images.Heif
{
    public partial class HeicDocument
    {
        internal static Task<VideoFrame> DecodePrimaryFrameAsync(ReadOnlyMemory<byte> encoded,
            HeicDecodeOptions options, SampleAspectRatio sampleAspectRatio, MediaBufferAllocator allocator,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            HeifImageDocument document = new(encoded, options, HeifBox.Code("hvc1"));
            return document.DecodePrimaryFrameAsync(sampleAspectRatio, allocator, cancellationToken);
        }
    }
}

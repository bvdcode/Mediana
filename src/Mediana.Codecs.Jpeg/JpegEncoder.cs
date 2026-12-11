// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;

namespace Mediana.Codecs.Jpeg
{
    public static class JpegEncoder
    {
        /// <summary>Describes the full-range JFIF component samples accepted for direct planar encoding.</summary>
        public static VideoColorInfo GetComponentColor(VideoChromaSampling sampling) => JpegFrameEncoding.NativeColor(sampling);

        /// <summary>Writes baseline sequential JPEG from straight sRGB RGBA32 or full-range 8-bit JFIF samples.
        /// Retains the input and leaves the output open. A failed output must be discarded.
        /// Supports nonseekable streams. The default entropy tables use 17,024 allocator bytes plus fixed block workspace.
        /// Optimized entropy tables also retain the current image's entropy values.</summary>
        public static async Task<long> EncodeAsync(VideoFrame input, Stream destination, MediaBufferAllocator allocator,
            JpegEncodingOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(input);
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            if (!destination.CanWrite) { throw new ArgumentException("JPEG output must be writable.", nameof(destination)); }
            using VideoFrame retained = input.Retain();
            using JpegFrameEncoding encoding = new(retained.Format, options ?? new(), allocator);
            encoding.StartFrame();
            long written = 0;
            while (encoding.TryEncodeBatch(retained, cancellationToken, out ReadOnlyMemory<byte> batch))
            {
                await destination.WriteAsync(batch, cancellationToken).ConfigureAwait(false);
                written += batch.Length;
            }
            return written;
        }
    }
}

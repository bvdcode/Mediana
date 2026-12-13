// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Png;
using Mediana.Codecs.Webp;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Drawing;
using Mediana.Models.Mesh;
using System.Buffers;

namespace Mediana.MeshBenchmarks
{
    internal static class TurntablePreview
    {
        private const int Frames = 75;
        private const int StillFrame = 37;
        private static readonly MediaDuration FrameDuration = new(40, new TimeBase(1, 1000));

        internal static async Task WriteAsync(TriangleMesh mesh, string directory)
        {
            Directory.CreateDirectory(directory);
            Turntable turntable = new(Turntable.PreviewSize, Turntable.PreviewSamplesPerAxis, Turntable.DefaultWorkers);
            MediaBufferAllocator allocator = new(long.MaxValue, MemoryPool<byte>.Shared);
            await using FileStream loop = File.Create(Path.Combine(directory, "spot-turntable.webp"));
            await WebpAnimationEncoder.EncodeAsync(RenderFrames(mesh, turntable, allocator).ToAsyncEnumerable(), loop, allocator,
                new WebpEncodingOptions { Compression = WebpCompression.Lossy, Quality = 90 });

            using PixelBuffer pixels = MeshRenderer.Render(mesh, turntable.Frame((float)StillFrame / Frames), allocator: allocator);
            using VideoFrame frame = pixels.PublishVideoFrame();
            await using FileStream still = File.Create(Path.Combine(directory, "spot-frame.png"));
            await PngEncoder.EncodeAsync(frame, still, allocator);
        }

        private static IEnumerable<VideoFrame> RenderFrames(TriangleMesh mesh, Turntable turntable, MediaBufferAllocator allocator)
        {
            for (int i = 0; i < Frames; i++)
            {
                using PixelBuffer pixels = MeshRenderer.Render(mesh, turntable.Frame((float)i / Frames), allocator: allocator);
                using VideoFrame frame = pixels.PublishVideoFrame(duration: FrameDuration);
                yield return frame;
            }
        }
    }
}

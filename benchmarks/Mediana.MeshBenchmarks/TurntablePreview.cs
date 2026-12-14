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
        private const int PoseStride = 2;
        private const int FramesPerWindow = 10;
        private static readonly MediaDuration FrameDuration = new(40, new TimeBase(1, 1000));

        internal static async Task WriteAsync(TriangleMesh mesh, double[] timings, string directory)
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllLinesAsync(Path.Combine(directory, "frames.tsv"), Trace(timings));
            MediaBufferAllocator allocator = new(long.MaxValue, MemoryPool<byte>.Shared);
            await using FileStream loop = File.Create(Path.Combine(directory, "spot-turntable.webp"));
            await WebpAnimationEncoder.EncodeAsync(RenderFrames(mesh, timings.Length, allocator).ToAsyncEnumerable(), loop, allocator,
                new WebpEncodingOptions { Compression = WebpCompression.Lossy, Quality = 90 });

            using PixelBuffer pixels = MeshRenderer.Render(mesh, Turntable.Preview.Frame(0, timings.Length), allocator: allocator);
            using VideoFrame frame = pixels.PublishVideoFrame();
            await using FileStream still = File.Create(Path.Combine(directory, "spot-frame.png"));
            await PngEncoder.EncodeAsync(frame, still, allocator);
        }

        private static IEnumerable<string> Trace(double[] timings)
        {
            yield return "frame\tangle-deg\trender-ms\twindow-fps";
            for (int start = 0; start < timings.Length; start += FramesPerWindow)
            {
                int end = Math.Min(start + FramesPerWindow, timings.Length);
                double milliseconds = 0;
                for (int i = start; i < end; i++) { milliseconds += timings[i]; }
                double fps = 1000 * (end - start) / milliseconds;
                for (int i = start; i < end; i++)
                {
                    yield return FormattableString.Invariant($"{i + 1}\t{360d * i / timings.Length:F2}\t{timings[i]:F4}\t{fps:F3}");
                }
            }
        }

        private static IEnumerable<VideoFrame> RenderFrames(TriangleMesh mesh, int count, MediaBufferAllocator allocator)
        {
            for (int i = 0; i < count; i += PoseStride)
            {
                using PixelBuffer pixels = MeshRenderer.Render(mesh, Turntable.Preview.Frame(i, count), allocator: allocator);
                using VideoFrame frame = pixels.PublishVideoFrame(duration: FrameDuration);
                yield return frame;
            }
        }
    }
}

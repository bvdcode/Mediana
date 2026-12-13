// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Drawing;
using Mediana.Models.Mesh;
using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Mediana.MeshBenchmarks
{
    internal static class MeshBenchmark
    {
        private const int WarmupFrames = 32;
        private const int DefaultMeasuredFrames = 180;

        internal static async Task<int> RunAsync(string[] args)
        {
            if (args.Length == 2 && args[0] == "preview")
            {
                TriangleMesh mesh = await LoadSpotAsync();
                await TurntablePreview.WriteAsync(mesh, args[1]);
                return 0;
            }

            if (args.Length is 0 or 1 && (args.Length == 0 || args[0] == "measure"))
            {
                Turntable turntable = new(Turntable.PreviewSize, Turntable.PreviewSamplesPerAxis, Turntable.DefaultWorkers);
                Measure(await LoadSpotAsync(), turntable, DefaultMeasuredFrames);
                return 0;
            }

            if (args.Length == 5 && args[0] == "measure"
                && TryRead(args[1], 64, 1024, out int size)
                && TryRead(args[2], 1, 4, out int samplesPerAxis)
                && TryRead(args[3], Turntable.DefaultWorkers, int.MaxValue, out int workers) && workers != 0
                && TryRead(args[4], 32, 10_000, out int frames))
            {
                Measure(await LoadSpotAsync(), new(size, samplesPerAxis, workers), frames);
                return 0;
            }

            await Console.Error.WriteLineAsync("Usage: measure [<size> <samples-per-axis> <row-workers> <frames>] | preview <output-directory>");
            return 2;
        }

        private static Task<TriangleMesh> LoadSpotAsync() =>
            MeshReader.ReadFileAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "spot.obj"));

        private static bool TryRead(string input, int minimum, int maximum, out int number) =>
            int.TryParse(input, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number) && number >= minimum && number <= maximum;

        private static void Measure(TriangleMesh mesh, Turntable turntable, int frames)
        {
            MediaBufferAllocator allocator = new(long.MaxValue, MemoryPool<byte>.Shared);
            MeshRenderOptions[] poses = new MeshRenderOptions[frames];
            for (int i = 0; i < poses.Length; i++)
            {
                poses[i] = turntable.Frame((float)i / frames);
            }

            for (int i = 0; i < WarmupFrames; i++)
            {
                using PixelBuffer pixels = MeshRenderer.Render(mesh, poses[i * frames / WarmupFrames], allocator: allocator);
            }

            double[] latency = new double[frames];
            using Process process = Process.GetCurrentProcess();
            TimeSpan cpuStart = process.TotalProcessorTime;
            long allocatedStart = GC.GetTotalAllocatedBytes(precise: true);
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < frames; i++)
            {
                long frameStart = Stopwatch.GetTimestamp();
                using (PixelBuffer pixels = MeshRenderer.Render(mesh, poses[i], allocator: allocator))
                {
                    if (pixels.Pixels.IsEmpty) { throw new InvalidOperationException("The renderer returned no pixels."); }
                }
                latency[i] = Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds;
            }

            TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedStart;
            TimeSpan cpu = process.TotalProcessorTime - cpuStart;
            process.Refresh();
            if (allocator.AllocatedBytes != 0) { throw new InvalidOperationException("A render buffer is still in use."); }
            Array.Sort(latency);
            double p95 = latency[(int)Math.Ceiling(frames * .95) - 1];
            string runtime = RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "Native AOT";
            Console.WriteLine("runtime\tframework\tarchitecture\tlogical-cpus\tvertices\ttriangles\tsize\tsamples/pixel\tshadow-size\trow-workers\twarmup\tframes\tfps\tmean-ms\tp95-ms\tcpu-ms/frame\tmanaged-bytes/frame\tpeak-rss-bytes");
            Console.WriteLine(FormattableString.Invariant(
                $"{runtime}\t{RuntimeInformation.FrameworkDescription}\t{RuntimeInformation.ProcessArchitecture}\t{Environment.ProcessorCount}\t{mesh.Vertices.Length}\t{mesh.TriangleCount}\t{turntable.Size}\t{turntable.SamplesPerAxis * turntable.SamplesPerAxis}\t{Turntable.ShadowSize}\t{turntable.RowWorkers}\t{WarmupFrames}\t{frames}\t{frames / elapsed.TotalSeconds:F3}\t{elapsed.TotalMilliseconds / frames:F3}\t{p95:F3}\t{cpu.TotalMilliseconds / frames:F3}\t{allocated / (double)frames:F1}\t{process.PeakWorkingSet64}"));
        }
    }
}

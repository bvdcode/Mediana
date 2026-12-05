// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Diagnostics;
using System.Globalization;
using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;
using Mediana.Processing;

namespace Mediana.ProcessingBenchmarks
{
    internal static class IndexedProcessingBenchmark
    {
        public static async Task RunAsync(string[] args)
        {
            bool reopen = args.Length == 5 && args[4] == "--reopen";
            if (args.Length != 4 && !reopen)
            {
                throw new ArgumentException("Use indexed input output-directory segment-seconds indices [--reopen].");
            }
            long seconds = long.Parse(args[2], CultureInfo.InvariantCulture);
            int[] indices = args[3].Split(',').Select(index => int.Parse(index, CultureInfo.InvariantCulture)).ToArray();
            Directory.CreateDirectory(args[1]);
            MediaBufferAllocator allocator = new(long.MaxValue);
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new MatroskaReaderFactory())
                .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
                .AddVideoDecoder(new H264DecoderFactory())
                .AddAudioDecoder(new AacDecoderFactory())
                .AddContainerWriter(new MpegTsWriterFactory())
                .Build();
            await using MeasuredSeekableFile input = new(args[0]);
            await using RandomAccessStreamByteSource source = new(input, leaveOpen: true);
            await using MeasuredByteSource measured = new(source);
            using Process process = Process.GetCurrentProcess();
            Stopwatch watch = Stopwatch.StartNew();
            await using ContainerSession container = await engine.OpenContainerAsync(measured, allocator, new());
            int video = container.Streams.First(track => track.Kind == MediaKind.Video).StreamIndex;
            int audio = container.Streams.First(track => track.Kind == MediaKind.Audio).StreamIndex;
            Console.WriteLine(FormattableString.Invariant($"open: elapsed-ms={watch.Elapsed.TotalMilliseconds:F3}; bytes={measured.BytesRead}; seeks={input.Seeks}; live-bytes={allocator.AllocatedBytes}"));
            watch.Restart();
            long beforePlan = measured.BytesRead;
            using VideoSegmentPlan plan = container.PlanVideoSegments(video, new MediaDuration(seconds, new TimeBase(1, 1)), allocator);
            Console.WriteLine(FormattableString.Invariant($"plan: elapsed-ms={watch.Elapsed.TotalMilliseconds:F3}; bytes={measured.BytesRead - beforePlan}; segments={plan.Count}"));

            H264EncoderFactory encoder = new(new H264EncoderOptions { Quantizer = 26, EntropyCoding = H264EntropyCoding.Cabac });
            VideoPreparationOptions preparation = new()
            {
                ColorResolver = VideoColorPolicy.ResolveForEncoding,
                OutputPixelFormat = VideoPixelFormat.Yuv420P8
            };
            MediaTrackRequest[] tracks =
            [
                new VideoEncodingRequest(video, 0, encoder, preparation) { OverlapPreparation = true },
                new AudioEncodingRequest(audio, 1, new AacEncoderFactory())
            ];
            for (int request = 0; request < indices.Length; request++)
            {
                int index = indices[request];
                MediaProcessingOptions options = new() { Selection = plan[index] };
                string path = Path.Combine(args[1], FormattableString.Invariant($"{request}-{index}.ts"));
                long beforeRead = measured.BytesRead;
                long beforeSeeks = input.Seeks;
                TimeSpan cpu = process.TotalProcessorTime;
                watch.Restart();
                MediaProcessingResult result;
                await using (FileStream destination = new(path, FileMode.CreateNew, FileAccess.Write))
                {
                    result = reopen
                        ? await engine.ProcessAsync(measured, destination, "mpegts", tracks, allocator, options)
                        : await engine.ProcessIndexedAsync(container, destination, "mpegts", tracks, allocator, options);
                }
                Console.WriteLine(FormattableString.Invariant($"segment: index={index}; elapsed-ms={watch.Elapsed.TotalMilliseconds:F3}; cpu-ms={(process.TotalProcessorTime - cpu).TotalMilliseconds:F3}; bytes={measured.BytesRead - beforeRead}; seeks={input.Seeks - beforeSeeks}; video-frames={result.Tracks[0].Frames}; audio-samples={result.Tracks[1].SamplesPerChannel}"));
            }
        }
    }
}

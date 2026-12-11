// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using Mediana.Codecs;
using Mediana.Codecs.Jpeg;
using Mediana.Containers;
using Mediana.Containers.Avi;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.OperationComparison
{
    internal static class MjpegEncodingComparison
    {
        internal static async Task RunAsync(string inputPath, string outputPath, int width, int height,
            int framesPerSecond, int quality, VideoChromaSampling sampling, bool optimizeHuffman)
        {
            VideoPixelFormat layout = sampling switch
            {
                VideoChromaSampling.Monochrome => VideoPixelFormat.Gray8,
                VideoChromaSampling.Sampling420 => VideoPixelFormat.Yuv420P8,
                VideoChromaSampling.Sampling422 => VideoPixelFormat.Yuv422P8,
                VideoChromaSampling.Sampling444 => VideoPixelFormat.Yuv444P8,
                _ => throw new ArgumentOutOfRangeException(nameof(sampling))
            };
            VideoFormat format = new(width, height, layout, JpegEncoder.GetComponentColor(sampling), SampleAspectRatio.Square);
            PlaneLayout[] planes = format.CreateTightLayout();
            PlaneLayout last = planes[^1];
            int frameBytes = checked(last.Offset + last.Stride * last.Height);
            TimeBase clock = new(1, framesPerSecond);
            MediaDuration duration = new(1, clock);
            MediaBufferAllocator allocator = new(512L * 1024 * 1024, MemoryPool<byte>.Shared);
            await using FileStream source = File.OpenRead(inputPath);
            if (source.Length == 0 || source.Length % frameBytes != 0)
            {
                throw new InvalidDataException("The planar source must contain complete input pictures.");
            }
            long count = source.Length / frameBytes;
            JpegEncodingOptions options = new() { Quality = quality, ChromaSampling = sampling, OptimizeHuffmanTables = optimizeHuffman };
            using IMediaEncoder<VideoFrame> encoder = new MjpegEncoderFactory(options).Create(format, clock, allocator);
            await using FileStream output = new(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            await using IContainerWriter writer = new AviWriterFactory().Create(output, [encoder.Stream], allocator);
            long payloadBytes = 0;
            for (long index = 0; index < count; index++)
            {
                using WritableMediaBuffer writable = allocator.Allocate(frameBytes);
                await source.ReadExactlyAsync(writable.Memory);
                using MediaBuffer buffer = writable.Publish();
                using VideoFrame frame = new(format, buffer, planes, new MediaTimestamp(index, clock), duration);
                if (encoder.TrySend(frame) != CodecInputStatus.Accepted)
                {
                    throw new InvalidOperationException("The Motion JPEG encoder did not accept the input picture.");
                }
                using MediaPacket packet = encoder.Receive().Value;
                await writer.WritePacketAsync(packet);
                payloadBytes += packet.Data.Length;
            }
            encoder.CompleteInput();
            await writer.CompleteAsync();
            if (encoder.Receive().Status != CodecOutputStatus.EndOfStream || allocator.AllocatedBytes != 0)
            {
                throw new InvalidOperationException("The encoder or muxer retained resources after finalization.");
            }
            await output.FlushAsync();
            await Console.Out.WriteLineAsync(FormattableString.Invariant($"pictures={count}; packet-bytes={payloadBytes}; retained-bytes=0"));
        }
    }
}

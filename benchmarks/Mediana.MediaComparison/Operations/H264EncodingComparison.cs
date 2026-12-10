// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Diagnostics;
using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Containers.Mp4;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;
using Mediana.Processing;

namespace Mediana.OperationComparison
{
    internal static class H264EncodingComparison
    {
        internal static Task TranscodeBaselineAsync(string input, string destination, int bitRate, bool parallelSlices)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bitRate);
            H264EncoderOptions encoder = new()
            {
                Quantizer = 26,
                EntropyCoding = H264EntropyCoding.Cavlc,
                ParallelSliceEncoding = parallelSlices,
                RateControl = new() { BitRate = bitRate, BufferDuration = TimeSpan.FromSeconds(2) }
            };
            return TranscodeAsync(input, destination, encoder, 64L * 1024 * 1024, buffered: true, frameCapacity: null);
        }

        internal static Task TranscodeFastCabacAsync(string input, string destination, int quantizer, bool buffered,
            int? frameCapacity, bool integerMotionSearch, H264BidirectionalEncodingOptions? bidirectionalPrediction)
        {
            H264EncoderOptions encoder = new()
            {
                Quantizer = quantizer,
                EntropyCoding = H264EntropyCoding.Cabac,
                Deblocking = new(),
                IntegerMotionSearch = integerMotionSearch,
                BidirectionalPrediction = bidirectionalPrediction,
                TemporalQuantization = true
            };
            return TranscodeAsync(input, destination, encoder, 320L * 1024 * 1024, buffered, frameCapacity);
        }

        private static async Task TranscodeAsync(string input, string destination, H264EncoderOptions encoder,
            long inputBudget, bool buffered, int? frameCapacity)
        {
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
                .AddVideoDecoder(new H264DecoderFactory())
                .AddVideoEncoder(new H264EncoderFactory(encoder))
                .AddContainerWriter(new MpegTsWriterFactory())
                .Build();
            MediaBufferAllocator allocator = new(512 * 1024 * 1024, MemoryPool<byte>.Shared);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(input));
            await using FileStream output = new(destination, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            MediaOperationProgress result = await engine.TranscodeVideoAsync(source, output, "h264", "mpegts", allocator,
                new()
                {
                    OmitAudio = true,
                    BufferPreparedFrames = buffered,
                    ParallelVideoFrameCapacity = frameCapacity,
                    Input = new() { BufferBudgetBytes = inputBudget },
                    OutputPixelFormat = VideoPixelFormat.Yuv420P8,
                    ColorResolver = VideoColorPolicy.ResolveForEncoding
                });
            await output.FlushAsync();
            if (!result.IsComplete || result.Frames == 0 || allocator.AllocatedBytes != 0)
            {
                throw new InvalidDataException("Transcoding left retained media or did not complete.");
            }
            await Console.Out.WriteLineAsync(FormattableString.Invariant(
                $"pictures={result.Frames}; packet-bytes={result.PayloadBytes}; eof=true; retained-bytes=0"));
        }

        internal static async Task RunAsync(string inputPath, string destination, int quantizer, int bitRate, int keyFrames,
            H264EntropyCoding entropy = H264EntropyCoding.Cavlc, H264MacroblockAnalysis analysis = H264MacroblockAnalysis.Fast,
            H264DeblockingOptions? deblocking = null, MemoryPool<byte>? bufferPool = null,
            H264BidirectionalEncodingOptions? bidirectionalPrediction = null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(bitRate);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(keyFrames);
            using Process process = Process.GetCurrentProcess();
            long allocated = GC.GetTotalAllocatedBytes(true);
            TimeSpan cpu = process.TotalProcessorTime;
            Stopwatch watch = Stopwatch.StartNew();
            MediaBufferAllocator allocator = bufferPool is null ? new(int.MaxValue) : new(int.MaxValue, bufferPool);
            await using FileStream input = new(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
            Yuv4MpegInput source = await Yuv4MpegInput.OpenAsync(input);
            H264EncoderOptions options = new()
            {
                Quantizer = quantizer,
                EntropyCoding = entropy,
                MacroblockAnalysis = analysis,
                Deblocking = deblocking,
                BidirectionalPrediction = bidirectionalPrediction,
                TemporalQuantization = bidirectionalPrediction is not null,
                KeyFrameInterval = TimeSpan.FromSeconds((double)keyFrames * source.Clock.Numerator / source.Clock.Denominator),
                RateControl = bitRate == 0 ? null : new() { BitRate = bitRate, BufferDuration = TimeSpan.FromSeconds(2) }
            };
            MediaOperationProgress result;
            await using FileStream output = new(destination, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536, FileOptions.Asynchronous);
            using (H264Encoder encoder = H264Encoder.Create(source.Format, source.Clock, allocator, options))
            {
                await using MpegTsWriter writer = MpegTsWriter.Create(output, [encoder.Stream], allocator);
                result = await MediaOperations.EncodeVideoAsync(token => source.ReadFrameAsync(allocator, token), encoder, writer);
            }
            await output.FlushAsync();
            if (!result.IsComplete || result.Frames == 0 || result.Frames != result.Packets ||
                allocator.AllocatedBytes != 0 || input.Position != input.Length)
            {
                throw new InvalidDataException("Encoding did not complete with one packet per input picture and zero retained buffers.");
            }
            watch.Stop();
            cpu = process.TotalProcessorTime - cpu;
            allocated = GC.GetTotalAllocatedBytes(true) - allocated;
            process.Refresh();
            await Console.Out.WriteLineAsync(FormattableString.Invariant(
                $"pictures={result.Frames}; packet-bytes={result.PayloadBytes}; eof=true; retained-bytes=0; elapsed-ms={watch.Elapsed.TotalMilliseconds:F3}; cpu-ms={cpu.TotalMilliseconds:F3}; allocated-bytes={allocated}; peak-rss-bytes={process.PeakWorkingSet64}"));
        }
    }
}

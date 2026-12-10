// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using Mediana.Codecs;
using Mediana.Codecs.Av1;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.OperationComparison
{
    internal static class Av1EncodingComparison
    {
        internal static async Task RunAsync(string inputPath, string outputPath, int frameCount)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameCount);
            MediaBufferAllocator allocator = new(512L * 1024 * 1024, MemoryPool<byte>.Shared);
            await using FileStream source = File.OpenRead(inputPath);
            Yuv4MpegInput input = await Yuv4MpegInput.OpenAsync(source);
            using IMediaEncoder<VideoFrame> encoder = new Av1LosslessEncoderFactory().Create(input.Format, input.Clock, allocator);
            await using FileStream output = new(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            long bytes = 0;
            for (int index = 0; index < frameCount; index++)
            {
                using VideoFrame frame = await input.ReadFrameAsync(allocator, CancellationToken.None)
                    ?? throw new EndOfStreamException("The YUV4MPEG2 source ended before the requested frame count.");
                if (encoder.TrySend(frame) != CodecInputStatus.Accepted)
                {
                    throw new InvalidOperationException("The AV1 encoder did not accept the input picture.");
                }
                using MediaPacket packet = encoder.Receive().Value;
                await output.WriteAsync(packet.Data);
                bytes += packet.Data.Length;
            }
            encoder.CompleteInput();
            if (encoder.Receive().Status != CodecOutputStatus.EndOfStream || allocator.AllocatedBytes != 0)
            {
                throw new InvalidOperationException("The AV1 encoder did not drain all of its output.");
            }
            await output.FlushAsync();
            await Console.Out.WriteLineAsync(FormattableString.Invariant($"pictures={frameCount}; obu-bytes={bytes}; retained-bytes=0"));
        }
    }
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using Mediana.Codecs;
using Mediana.Codecs.Av1;
using Mediana.Containers;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.OperationComparison
{
    internal static class Av1EncodingComparison
    {
        internal static async Task RunAsync(string inputPath, string outputPath, int frameCount, int? quantizerIndex = null, int keyFrameInterval = 1)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameCount);
            MediaBufferAllocator allocator = new(512L * 1024 * 1024, MemoryPool<byte>.Shared);
            await using FileStream source = File.OpenRead(inputPath);
            Yuv4MpegInput input = await Yuv4MpegInput.OpenAsync(source);
            IVideoEncoderFactory factory = quantizerIndex is int quantizer
                ? new Av1EncoderFactory(quantizer, keyFrameInterval) : new Av1LosslessEncoderFactory();
            using IMediaEncoder<VideoFrame> encoder = factory.Create(input.Format, input.Clock, allocator);
            await using FileStream output = new(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            await using IContainerWriter? writer = quantizerIndex is not null ? new Mp4WriterFactory().Create(output, [encoder.Stream], allocator) : null;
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
                if (writer is null) { await output.WriteAsync(packet.Data); }
                else { await writer.WritePacketAsync(packet); }
                bytes += packet.Data.Length;
            }
            encoder.CompleteInput();
            if (encoder.Receive().Status != CodecOutputStatus.EndOfStream || allocator.AllocatedBytes != 0)
            {
                throw new InvalidOperationException("The AV1 encoder did not drain all of its output.");
            }
            if (writer is not null) { await writer.CompleteAsync(); }
            await output.FlushAsync();
            string byteField = writer is null ? "obu-bytes" : "packet-bytes";
            await Console.Out.WriteLineAsync(FormattableString.Invariant($"pictures={frameCount}; {byteField}={bytes}; retained-bytes=0"));
        }
    }
}

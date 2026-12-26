// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.OperationComparison
{
    internal static class Yuv4MpegEncodingComparison
    {
        internal static async Task RunAsync(string inputPath, string outputPath, int frameCount,
            IVideoEncoderFactory factory, IContainerWriterFactory? container = null)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameCount);
            MediaBufferAllocator allocator = new(512L * 1024 * 1024, MemoryPool<byte>.Shared);
            await using FileStream source = File.OpenRead(inputPath);
            Yuv4MpegInput input = await Yuv4MpegInput.OpenAsync(source);
            await using FileStream output = new(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            long bytes = 0;
            bool hasContainer = container is not null;
            using (IMediaEncoder<VideoFrame> encoder = factory.Create(input.Format, input.Clock, allocator))
            {
                await using IContainerWriter? writer = container?.Create(output, [encoder.Stream], allocator);
                for (int index = 0; index < frameCount; index++)
                {
                    using VideoFrame frame = await input.ReadFrameAsync(allocator, CancellationToken.None)
                        ?? throw new EndOfStreamException("The YUV4MPEG2 source ended before the requested frame count.");
                    if (encoder.TrySend(frame) != CodecInputStatus.Accepted)
                    {
                        throw new InvalidOperationException("The video encoder did not accept the input picture.");
                    }
                    using MediaPacket packet = encoder.Receive().Value;
                    if (writer is null) { await output.WriteAsync(packet.Data); }
                    else { await writer.WritePacketAsync(packet); }
                    bytes += packet.Data.Length;
                }
                encoder.CompleteInput();
                if (writer is not null) { await writer.CompleteAsync(); }
                if (encoder.Receive().Status != CodecOutputStatus.EndOfStream)
                {
                    throw new InvalidOperationException("The video encoder did not drain all of its output.");
                }
            }
            if (allocator.AllocatedBytes != 0) { throw new InvalidOperationException("The video encoder retained media buffers."); }
            await output.FlushAsync();
            string byteField = hasContainer ? "packet-bytes" : "obu-bytes";
            await Console.Out.WriteLineAsync(FormattableString.Invariant($"pictures={frameCount}; {byteField}={bytes}; retained-bytes=0"));
        }
    }
}

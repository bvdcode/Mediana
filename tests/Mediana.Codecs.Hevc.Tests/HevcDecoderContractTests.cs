// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Codecs.Hevc.Tests
{
    public class HevcDecoderContractTests
    {
        [Theory]
        [InlineData("main8")]
        [InlineData("main10")]
        public async Task BackpressureDoesNotConsumePacketsAndResetRestoresDecoderAfterCancellation(string name)
        {
            MediaBufferAllocator inputAllocator = new(1024 * 1024), allocator = new(1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", name + ".mp4")));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, inputAllocator);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new HevcDecoderFactory().Create(reader.Streams[0], allocator);
            int next = 0;
            while (true)
            {
                using MediaPacket packet = await reader.ReadPacketAtAsync(0, next++);
                if (decoder.TrySend(packet) == CodecInputStatus.OutputRequired) { break; }
            }
            using VideoFrame retained = decoder.Receive().Value;
            byte[] original = retained.Data.ToArray();
            decoder.Reset();
            Assert.Equal(original, retained.Data.ToArray());
            retained.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
            using MediaPacket first = await reader.ReadPacketAtAsync(0, 0);
            using CancellationTokenSource cancellation = new(); await cancellation.CancelAsync();
            Assert.ThrowsAny<OperationCanceledException>(() => decoder.TrySend(first, cancellation.Token));
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Throws<InvalidOperationException>(() => decoder.Receive());
            decoder.Reset();
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(first));
            decoder.CompleteInput();
            using VideoFrame restarted = decoder.Receive().Value;
            Assert.Equal(original, restarted.Data.ToArray());
            Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);
            restarted.Dispose(); decoder.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task PredictiveStartIsRejectedAndRandomAccessComesFromSliceHeaders()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "main8.mp4")));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            HevcDecoderFactory factory = new();
            using IMediaCodec<MediaPacket, VideoFrame> decoder = factory.Create(reader.Streams[0], allocator);
            IRandomAccessInspector inspector = factory.CreateRandomAccessInspector(reader.Streams[0]);
            using MediaPacket first = await reader.ReadPacketAtAsync(0, 0);
            using MediaPacket predictive = await reader.ReadPacketAtAsync(0, 1);
            Assert.True(inspector.IsRandomAccess(first)); Assert.False(inspector.IsRandomAccess(predictive));
            Assert.Throws<InvalidDataException>(() => decoder.TrySend(predictive));
            decoder.Reset(); Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(first));
        }

        [Fact]
        public async Task CraAfterEndOfSequenceDiscardsPicturesStillWaitingForOutput()
        {
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "gop8.mp4");
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new HevcDecoderFactory().Create(reader.Streams[0], allocator);
            const int firstCraPacket = 9;
            int framesBeforeMarker = 0;
            for (int index = 0; index < firstCraPacket; index++)
            {
                using MediaPacket packet = await reader.ReadPacketAtAsync(0, index);
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                CodecOutput<VideoFrame> next = decoder.Receive();
                while (next.Status == CodecOutputStatus.Available)
                {
                    next.Value.Dispose();
                    framesBeforeMarker++;
                    next = decoder.Receive();
                }
                Assert.Equal(CodecOutputStatus.InputRequired, next.Status);
            }
            Assert.InRange(framesBeforeMarker, 1, firstCraPacket - 1);

            ReadOnlySpan<byte> marker = [0, 0, 0, 2, 0x48, 1];
            using WritableMediaBuffer writable = allocator.Allocate(marker.Length);
            marker.CopyTo(writable.Span);
            using MediaBuffer bytes = writable.Publish();
            using MediaPacket endOfSequence = new(0, bytes);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(endOfSequence));
            Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);

            using MediaPacket cra = await reader.ReadPacketAtAsync(0, firstCraPacket);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(cra));
            decoder.CompleteInput();
            using VideoFrame frame = decoder.Receive().Value;
            Assert.Equal(cra.PresentationTime, frame.Timestamp);
            Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);
        }
    }
}

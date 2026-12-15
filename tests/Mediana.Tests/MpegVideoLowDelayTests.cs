// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Mpeg2;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.IO;

namespace Mediana.Tests
{
    public class MpegVideoLowDelayTests
    {
        private static TimeBase Clock => new(1, 25);
        private static string Fixtures => Path.Combine(AppContext.BaseDirectory, "Data");

        [Theory]
        [InlineData("Mpeg1Video", "ipb.m1v", false)]
        [InlineData("ReadSupport", "mpeg2-422.m2v", false)]
        [InlineData("ReadSupport", "mpeg2-422.m2v", true)]
        public async Task FirstPictureDoesNotWaitForAnotherReferenceOrTheEndOfInput(string folder, string file, bool signaled)
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(Fixtures, folder, file));
            if (signaled) { SignalLowDelay(input); }
            int second = PictureStart(input, 1);
            int third = PictureStart(input, 2);
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Mpeg1ElementaryReaderFactory())
                .AddContainer(new Mpeg2ElementaryReaderFactory())
                .AddVideoDecoder(new Mpeg1DecoderFactory { AssumeNoBFrames = !signaled })
                .AddVideoDecoder(new Mpeg2DecoderFactory { AssumeNoBFrames = !signaled })
                .Build();

            await using AppendableByteSource source = new();
            source.Append(input.AsSpan(0, second + 3));
            using CancellationTokenSource stop = new(TimeSpan.FromSeconds(10));
            await using VideoSession session = await engine.OpenVideoAsync(source, cancellationToken: stop.Token);
            Task<VideoFrame?> pending = session.ReadFrameAsync(stop.Token).AsTask();
            Assert.False(pending.IsCompleted);
            source.Append(input.AsSpan(second + 3, 1));
            using VideoFrame first = Assert.IsType<VideoFrame>(await pending);
            Assert.Equal(new MediaTimestamp(0, Clock), first.Timestamp);
            Assert.Null(source.Length);

            source.Append(input.AsSpan(second + 4, third - second - 4));
            source.Complete();
            using VideoFrame last = Assert.IsType<VideoFrame>(await session.ReadFrameAsync(stop.Token));
            Assert.Equal(new MediaTimestamp(1, Clock), last.Timestamp);
            Assert.Null(await session.ReadFrameAsync(stop.Token));
        }

        [Fact]
        public async Task AccessUnitsReleaseObsoleteReferencesAndRejectUnexpectedBPicturesUntilReset()
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(Fixtures, "Mpeg1Video", "ipb.m1v"));
            int second = PictureStart(input, 1);
            int third = PictureStart(input, 2);
            int fourth = PictureStart(input, 3);
            using MediaPacket intra = Packet(input.AsSpan(0, second), 5);
            using MediaPacket predicted = Packet(input.AsSpan(second, third - second), 8);
            using MediaPacket bidirectional = Packet(input.AsSpan(third, fourth - third), 6);
            MediaBufferAllocator allocator = new(long.MaxValue);
            EncodedStreamInfo stream = new(0, MediaKind.Video, "mpeg1video", StreamFormats.Mpeg1Picture, Clock);
            Mpeg1DecoderFactory factory = new() { AssumeNoBFrames = true };
            using IMediaCodec<MediaPacket, VideoFrame> decoder = factory.Create(stream, allocator);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(intra));
            Assert.Equal(CodecInputStatus.OutputRequired, decoder.TrySend(predicted));
            using (VideoFrame first = decoder.Receive().Value)
            {
                Assert.Equal(intra.PresentationTime, first.Timestamp);
            }
            long oneSurface = allocator.AllocatedBytes;
            Assert.True(oneSurface > 0);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(predicted));
            using (VideoFrame secondFrame = decoder.Receive().Value)
            {
                Assert.Equal(predicted.PresentationTime, secondFrame.Timestamp);
                Assert.Equal(oneSurface, allocator.AllocatedBytes);
            }
            Assert.Throws<InvalidDataException>(() => decoder.TrySend(bidirectional));
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Throws<InvalidOperationException>(() => decoder.Receive());
            decoder.Reset();
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(intra));
            decoder.CompleteInput();
            using VideoFrame retained = decoder.Receive().Value;
            Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);
            decoder.Dispose();
            Assert.Equal(intra.PresentationTime, retained.Timestamp);
            Assert.NotEmpty(retained.GetRow(0, 0).ToArray());
            retained.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task LowDelaySequenceBetweenReorderedSequencesDrainsEachPictureExactlyOnce()
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(Fixtures, "ReadSupport", "mpeg2-422.m2v"));
            int size = PictureStart(input, 1);
            using MediaPacket before = Packet(input.AsSpan(0, size), 4);
            using MediaPacket after = Packet(input.AsSpan(0, size), 6);
            SignalLowDelay(input);
            using MediaPacket immediate = Packet(input.AsSpan(0, size), 5);
            EncodedStreamInfo stream = new(0, MediaKind.Video, "mpeg2video", StreamFormats.Mpeg2Picture, Clock);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new Mpeg2DecoderFactory().Create(stream, new(long.MaxValue));
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(before));
            Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(immediate));
            using VideoFrame first = decoder.Receive().Value;
            Assert.Equal(before.PresentationTime, first.Timestamp);
            Assert.Equal(CodecInputStatus.OutputRequired, decoder.TrySend(after));
            using VideoFrame second = decoder.Receive().Value;
            Assert.Equal(immediate.PresentationTime, second.Timestamp);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(after));
            Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);
            decoder.CompleteInput();
            using VideoFrame last = decoder.Receive().Value;
            Assert.Equal(after.PresentationTime, last.Timestamp);
            Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);
        }

        [Fact]
        public async Task LowDelayWaitsForBothFieldsWithoutWaitingForTheNextFrame()
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(Fixtures, "ReadSupport", "mpeg2-field-pairs.m2v"));
            SignalLowDelay(input);
            int second = PictureStart(input, 1);
            int third = PictureStart(input, 2);
            using MediaPacket top = Packet(input.AsSpan(0, second), 12);
            using MediaPacket bottom = Packet(input.AsSpan(second, third - second), 12);
            EncodedStreamInfo stream = new(0, MediaKind.Video, "mpeg2video", StreamFormats.Mpeg2Picture, Clock);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new Mpeg2DecoderFactory().Create(stream, new(long.MaxValue));
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(top));
            Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(bottom));
            using VideoFrame frame = decoder.Receive().Value;
            Assert.Equal(top.PresentationTime, frame.Timestamp);
            Assert.Equal(VideoScanMode.TopFieldFirst, frame.Format.ScanMode);
            decoder.CompleteInput();
            Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);
        }

        private static void SignalLowDelay(Span<byte> data)
        {
            ReadOnlySpan<byte> sequenceExtension = [0, 0, 1, 0xb5];
            int extension = data.IndexOf(sequenceExtension);
            Assert.True(extension >= 0);
            Assert.Equal(1, data[extension + 4] >> 4);
            data[extension + 9] |= 0x80;
        }

        private static int PictureStart(ReadOnlySpan<byte> input, int index)
        {
            ReadOnlySpan<byte> start = [0, 0, 1, 0];
            int offset = 0;
            for (int i = 0; i <= index; i++)
            {
                int next = input[offset..].IndexOf(start);
                Assert.True(next >= 0);
                offset += next + start.Length;
            }
            return offset - start.Length;
        }

        private static MediaPacket Packet(ReadOnlySpan<byte> data, int timestamp)
        {
            MediaBufferAllocator allocator = new(long.MaxValue);
            using WritableMediaBuffer writable = allocator.Allocate(data.Length);
            data.CopyTo(writable.Span);
            using MediaBuffer buffer = writable.Publish();
            return new(0, buffer, new(timestamp, Clock));
        }
    }
}

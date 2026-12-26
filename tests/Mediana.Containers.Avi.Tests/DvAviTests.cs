// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Dv;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.IO;
using Mediana.Tests;

namespace Mediana.Containers.Avi.Tests
{
    public class DvAviTests
    {
        [Fact]
        public Task PalFrameAndNonAlignedSeekMatchReference() =>
            DvAviTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Dv"));

        [Fact]
        public async Task WrongStreamDoesNotDiscardPendingPictureAndResetReopensInput()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Dv", "pal.avi");
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using AviReader reader = await AviReader.OpenAsync(source, allocator);
            EncodedStreamInfo stream = Assert.Single(reader.Streams, item => item.Kind == MediaKind.Video);
            using MediaPacket packet = await reader.ReadPacketAtAsync(stream.StreamIndex, 0);
            using IIntraFrameVideoDecoder decoder = Assert.IsAssignableFrom<IIntraFrameVideoDecoder>(
                new DvDecoderFactory().Create(stream, allocator));

            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
            using MediaBuffer data = packet.RetainData();
            using MediaPacket wrongStream = new(stream.StreamIndex + 1, data);
            Assert.Throws<ArgumentException>(() => decoder.TrySend(wrongStream));

            decoder.CompleteInput();
            using VideoFrame frame = decoder.Receive().Value;
            Assert.Equal(packet.PresentationTime, frame.Timestamp);
            Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);

            decoder.Reset();
            Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
            using VideoFrame repeated = decoder.Receive().Value;
            Assert.True(frame.Data.Span.SequenceEqual(repeated.Data.Span));
        }
    }
}

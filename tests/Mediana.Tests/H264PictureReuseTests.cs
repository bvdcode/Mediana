// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.H264;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Tests
{
    public class H264PictureReuseTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AmortizedAllocationAndRetainedPacketsRemainIndependentOfReconstruction(bool intraOnly) => H264PictureReuseTestInput.Verify(intraOnly);

        [Fact]
        public void ResetClearsCodingContextsWithoutReallocatingOrChangingPixels()
        {
            MediaBufferAllocator allocator = new(65536);
            using H264Encoder encoder = H264Encoder.Create(H264EncoderTests.Format(32, 32), new(1, 1000), allocator);
            H264SequenceParameterSet sequence = H264Configuration.Parse(encoder.Stream.Configuration.Span).Sequences[0];
            using H264Picture picture = new(sequence, allocator, H264SliceKind.P);
            picture.FirstMacroblock = 3;
            picture.Modes.Fill(42);
            picture.Quantizers.Fill(51);
            picture.MacroblockFlags.Fill(H264MacroblockFlags.Transform8x8);
            picture.ReferenceIndices(H264ReferenceList.L0).Fill(7);
            picture.MotionX(H264ReferenceList.L0).Fill(-37);
            picture.MotionY(H264ReferenceList.L0).Fill(25);
            for (int plane = 0; plane < 3; plane++)
            {
                picture.Counts(plane).Fill(16);
                picture.Plane(plane).Fill((byte)(100 + plane));
            }
            long held = allocator.AllocatedBytes;
            picture.ResetForEncoding();
            Assert.Equal(held, allocator.AllocatedBytes);
            Assert.Equal(0, picture.FirstMacroblock);
            Assert.False(picture.Modes.ContainsAnyExcept(byte.MaxValue));
            Assert.False(picture.ReferenceIndices(H264ReferenceList.L0).ContainsAnyExcept(byte.MaxValue));
            Assert.False(picture.Quantizers.ContainsAnyExcept((byte)0));
            Assert.False(MemoryMarshal.AsBytes(picture.MacroblockFlags).ContainsAnyExcept((byte)0));
            Assert.False(picture.MotionX(H264ReferenceList.L0).ContainsAnyExcept(0));
            Assert.False(picture.MotionY(H264ReferenceList.L0).ContainsAnyExcept(0));
            Assert.False(picture.MotionAt(H264ReferenceList.L0, 0, 0).Available);
            for (int plane = 0; plane < 3; plane++)
            {
                Assert.False(picture.Counts(plane).ContainsAnyExcept((byte)0));
                Assert.False(picture.Plane(plane).ContainsAnyExcept((byte)(100 + plane)));
            }
        }

        [Fact]
        public void EachEncoderWorkspaceRequiresOwnedUnpublishedPicturesWithMatchingReferenceLists()
        {
            MediaBufferAllocator allocator = new(65536);
            using H264Encoder encoder = H264Encoder.Create(H264EncoderTests.Format(32, 32), new(1, 1000), allocator);
            H264SequenceParameterSet sequence = H264Configuration.Parse(encoder.Stream.Configuration.Span).Sequences[0];
            using H264Picture picture = new(sequence, allocator, H264SliceKind.P);
            picture.Plane(0).Fill(73);
            picture.Plane(1).Fill(101);
            picture.Plane(2).Fill(145);
            using MediaBuffer published = picture.PublishPixels();
            Assert.Throws<InvalidOperationException>(picture.ResetForEncoding);
            Assert.Throws<InvalidOperationException>(() => picture.Plane(1).Clear());
            Assert.False(picture.ReadPlane(1).ContainsAnyExcept((byte)101));
            using H264Picture bidirectional = new(sequence, allocator, H264SliceKind.B);
            Assert.Throws<InvalidOperationException>(bidirectional.ResetForEncoding);
            Assert.Throws<InvalidOperationException>(picture.ResetForBidirectionalEncoding);
            bidirectional.ReferenceIndices(H264ReferenceList.L1).Fill(7);
            bidirectional.ResetForBidirectionalEncoding();
            Assert.False(bidirectional.ReferenceIndices(H264ReferenceList.L1).ContainsAnyExcept(byte.MaxValue));
            picture.Dispose();
            Assert.Throws<ObjectDisposedException>(picture.ResetForEncoding);
            Assert.Throws<ObjectDisposedException>(() => picture.Modes.Clear());
            Assert.Throws<ObjectDisposedException>(() => picture.Plane(2).Clear());
            Assert.Throws<ObjectDisposedException>(() => _ = picture.ReadPlane(2).Length);
            Assert.False(published.Memory.Span[..1024].ContainsAnyExcept((byte)73));
            Assert.False(published.Memory.Span.Slice(1024, 256).ContainsAnyExcept((byte)101));
            Assert.False(published.Memory.Span[1280..].ContainsAnyExcept((byte)145));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FailureAfterSeveralPicturesReleasesBothWorkspacesAndPreservesCallerStorage(bool cancel)
        {
            MediaBufferAllocator allocator = new(65536);
            VideoFormat format = H264EncoderTests.Format(32, 32);
            using H264Encoder encoder = H264Encoder.Create(format, new(1, 1000), allocator);
            for (int index = 0; index < 4; index++)
            {
                using VideoFrame frame = H264EncoderTests.Frame(format, allocator, index);
                encoder.TrySend(frame);
                using MediaPacket packet = encoder.Receive().Value!;
            }
            using VideoFrame input = H264EncoderTests.Frame(format, allocator, 4);
            using CancellationTokenSource cancellation = new();
            WritableMediaBuffer? occupied = null;
            if (cancel)
            {
                cancellation.Cancel();
                Assert.ThrowsAny<OperationCanceledException>(() => encoder.TrySend(input, cancellation.Token));
            }
            else
            {
                occupied = allocator.Allocate(checked((int)(allocator.LimitBytes - allocator.AllocatedBytes)));
                Assert.Throws<MediaMemoryLimitException>(() => encoder.TrySend(input));
            }
            occupied?.Dispose();
            Assert.Equal(input.Data.Length, allocator.AllocatedBytes);
            encoder.Reset();
            encoder.TrySend(input);
            using MediaPacket replay = encoder.Receive().Value!;
            Assert.True(replay.IsKeyFrame);
            encoder.CompleteInput();
            encoder.Dispose();
            replay.Dispose();
            input.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}

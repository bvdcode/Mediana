// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Text;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats.Video;
using Mediana.Tests;

namespace Mediana.Codecs.Mpeg4Visual.Tests
{
    public class IndependentReconstructionTests
    {
        [Theory]
        [InlineData(null, false, 109)]
        [InlineData("XviD0012", true, 90)]
        [InlineData("XviD0069", false, 109)]
        public void PartialMacroblockReferenceEdgesMatchIndependentReconstruction(string? version, bool visibleEdges, int edgeLuma)
        {
            const int frameCount = 37;
            const int frameBytes = 96 * 72 * 3 / 2;
            string root = Path.Combine(AppContext.BaseDirectory, "Data");
            byte[] encoded = File.ReadAllBytes(Path.Combine(root, "partial-macroblock.m4v"));
            byte[] expected = File.ReadAllBytes(Path.Combine(root, "partial-macroblock.yuv"));
            if (version is not null)
            {
                ReadOnlySpan<byte> marker = "Lavc60.31.102"u8;
                int offset = encoded.AsSpan().IndexOf(marker);
                Assert.True(offset >= 0);
                Span<byte> userData = encoded.AsSpan(offset, marker.Length);
                userData.Fill((byte)' ');
                Encoding.ASCII.GetBytes(version, userData);
            }
            Mpeg4VisualConfiguration configuration = Mpeg4VisualConfiguration.Read(encoded);
            Assert.Equal(96, configuration.Width);
            Assert.Equal(72, configuration.Height);
            Assert.False(configuration.QuarterPel);
            Assert.Equal(frameCount * frameBytes, expected.Length);

            MediaBufferAllocator allocator = new(4 * 1024 * 1024, MemoryPool<byte>.Shared);
            List<string> warnings = [];
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new Mpeg4DecoderFactory(warnings.Add).Create(Mpeg4TestInput.Stream(encoded, true), allocator);
            int count = 0;
            foreach (byte[] bytes in Mpeg4TestInput.Packets(encoded))
            {
                using MediaPacket packet = Mpeg4TestInput.Packet(allocator, bytes);
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                Receive(CodecOutputStatus.InputRequired);
            }
            decoder.CompleteInput();
            Receive(CodecOutputStatus.EndOfStream);
            Assert.Equal(frameCount, count);
            if (visibleEdges) { Assert.Contains("legacy Xvid reference edges", Assert.Single(warnings)); }
            else { Assert.Empty(warnings); }
            decoder.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);

            void Receive(CodecOutputStatus required)
            {
                CodecOutput<VideoFrame> output = decoder.Receive();
                while (output.Status == CodecOutputStatus.Available)
                {
                    using VideoFrame frame = output.Value;
                    Assert.InRange(count, 0, frameCount - 1);
                    Assert.Equal(VideoPixelFormat.Yuv420P8, frame.Format.PixelFormat);
                    Assert.Equal(96, frame.Format.Width);
                    Assert.Equal(72, frame.Format.Height);
                    if (!visibleEdges) { Mpeg4TestInput.VerifyPixels(frame, expected.AsSpan(count * frameBytes, frameBytes)); }
                    if (count == 26) { Assert.InRange((int)frame.GetRow(0, 70)[72], edgeLuma - 6, edgeLuma + 6); }
                    count++;
                    output = decoder.Receive();
                }
                Assert.Equal(required, output.Status);
            }
        }
    }
}

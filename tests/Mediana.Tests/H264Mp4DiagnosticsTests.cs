// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;
using Mediana.Codecs.H264;
using Mediana.Containers.Mp4;
using Mediana.Core.Video;

namespace Mediana.Tests
{
    public class H264Mp4DiagnosticsTests
    {
        private const string Flat = "avc-diagnostics-flat.mp4";
        private static MediaEngine Engine { get; } = new MediaEngineBuilder()
            .AddContainer(new Mp4ReaderFactory()).AddVideoDecoder(new H264DecoderFactory()).Build();

        [Fact]
        public async Task FlatScalingReconstructsTheReferencePicture()
        {
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync(Flat));
            await using VideoSession session = await Engine.OpenVideoAsync(source);
            using VideoFrame picture = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int plane = 0; plane < picture.Planes.Count; plane++)
            {
                for (int row = 0; row < picture.Planes[plane].Height; row++)
                {
                    hash.AppendData(picture.GetRow(plane, row));
                }
            }
            Assert.Equal("1A2BBD94E436084FAF5D78F2F48BB2E32FB85BED02D6AB5178EE18D40A566BC6", Convert.ToHexString(hash.GetHashAndReset()));
        }

        [Theory]
        [InlineData("bypass", "qpprime_y_zero_transform_bypass_flag")]
        [InlineData("sequence-matrix", "seq_scaling_matrix_present_flag")]
        [InlineData("jvt", "pic_scaling_matrix_present_flag")]
        public async Task IdentifiesTheUnsupportedCodingParameter(string fixture, string field)
        {
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync($"avc-diagnostics-{fixture}.mp4"));
            NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() => Engine.OpenVideoAsync(source).AsTask());
            Assert.Contains(field, error.Message, StringComparison.Ordinal);
        }

        [Fact]
        public async Task ReportsTheOutOfRangeChromaFormat()
        {
            byte[] input = await Mp4TestData.ReadAsync(Flat);
            int sps = Mp4TestData.PayloadOffset(input, "avcC") + 8;
            Assert.Equal(0x67, input[sps]);
            input[sps + 4] = (byte)((input[sps + 4] & 0x03) | 0x94); // sps_id=0, chroma_format_idc=4
            await AssertInvalidAsync(input, "chroma_format_idc value 4 exceeds the permitted range 0..3");
        }

        [Theory]
        [InlineData(4, "lengthSizeMinusOne")]
        [InlineData(5, "numOfSequenceParameterSets")]
        [InlineData(-4, "chroma_format")]
        [InlineData(-3, "bit_depth_luma_minus8")]
        [InlineData(-2, "bit_depth_chroma_minus8")]
        public async Task ReportsTheAvccFieldAfterReservedBits(int index, string field)
        {
            byte[] input = await Mp4TestData.ReadAsync(Flat);
            int payload = Mp4TestData.PayloadOffset(input, "avcC");
            int end = payload - 8 + BinaryPrimitives.ReadInt32BigEndian(input.AsSpan(payload - 8));
            input[index >= 0 ? payload + index : end + index] &= 0x7f;
            await AssertInvalidAsync(input, $"reserved bits before avcC {field} must all be set");
        }

        [Theory]
        [InlineData(false, "Missing")]
        [InlineData(true, "Invalid")]
        public async Task ReportsTheEmulationPreventionErrorAndOffset(bool invalid, string reason)
        {
            byte[] input = await Mp4TestData.ReadAsync(Flat);
            int payload = Mp4TestData.PayloadOffset(input, "avcC");
            int length = BinaryPrimitives.ReadUInt16BigEndian(input.AsSpan(payload + 6));
            int ebsp = payload + 9;
            int location = input.AsSpan(ebsp, length - 1).IndexOf(new byte[] { 0, 0, 3 });
            Assert.True(location >= 0);
            if (invalid) { input[ebsp + location + 3] = 4; }
            else { input[ebsp + location + 2] = 2; }
            await AssertInvalidAsync(input, $"{reason} H.264 emulation prevention byte at EBSP offset {location + 2}");
        }

        private static async Task AssertInvalidAsync(byte[] input, string diagnostic)
        {
            await using TrackingRandomAccessSource source = new(input);
            InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => Engine.OpenVideoAsync(source).AsTask());
            Assert.Contains(diagnostic, error.Message, StringComparison.Ordinal);
        }
    }
}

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

        [Theory]
        [InlineData("flat", "033ED6992CFA5C150126C9F1E24577FCEEC94B1F72E0B09756A9E30DFBD3F248")]
        [InlineData("sequence-matrix", "494C0C953122AE046EEE34CF358F5B8BC98CC092A5E7FF3765B0BDE532798BF5")]
        [InlineData("jvt", "016F052E8B58F4AE1BB44B87BD43566336B2E5E18A426A131A039AC5A3F08221")]
        [InlineData("combined-matrices", "38883A7A9377B67A07D57576828D3C3189FCF314F0B5073EA513B74EC5A7DCC7")]
        [InlineData("custom-high422", "496AC5E204F183B3C0ECE895FC8EB20A4A8A88DFCF70956B452ACF7ED0EB1313")]
        [InlineData("custom-high444", "20D41A3B4F529D1BD7DF80D3DD66010C86BA6F0EDFDD824D6654D7CCA8C55D99")]
        [InlineData("custom-mbaff", "CB2DBFE90C61E060392B70B03943F97636DA468C862F0E1ED4BE5CEDFF710BFB")]
        public async Task ReconstructsEveryReferencePictureWithDeclaredScalingLists(string fixture, string expectedHash)
        {
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync($"avc-diagnostics-{fixture}.mp4"));
            await using VideoSession session = await Engine.OpenVideoAsync(source);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int frames = 0;
            while (await session.ReadFrameAsync() is VideoFrame picture)
            {
                using (picture)
                {
                    for (int plane = 0; plane < picture.Planes.Count; plane++)
                    {
                        for (int row = 0; row < picture.Planes[plane].Height; row++)
                        {
                            hash.AppendData(picture.GetRow(plane, row));
                        }
                    }
                }
                frames++;
            }
            Assert.Equal(8, frames);
            Assert.Equal(expectedHash, Convert.ToHexString(hash.GetHashAndReset()));
        }

        [Fact]
        public async Task IdentifiesUnsupportedTransformBypass()
        {
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync("avc-diagnostics-bypass.mp4"));
            NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() => Engine.OpenVideoAsync(source).AsTask());
            Assert.Contains("qpprime_y_zero_transform_bypass_flag", error.Message, StringComparison.Ordinal);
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

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.IO.Compression;
using System.Security.Cryptography;
using Mediana.Containers.Mp4;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.IO;
using Mediana.Tests;

namespace Mediana.Codecs.Hevc.Tests
{
    public class HevcAnnexBTests
    {
        [Theory]
        [InlineData("slices8", 8, false, false)]
        [InlineData("tiles-slices10", 10, false, false)]
        [InlineData("slices8", 8, true, false)]
        [InlineData("slices8", 8, false, true)]
        public async Task ForwardOnlyFragmentsPreserveEverySampleAndLeaveContainerClocksUnknown(string name, int depth,
            bool unspecifiedProfile, bool includeOtherLayer)
        {
            string fixture = Path.Combine(AppContext.BaseDirectory, "Data", name);
            (byte[] annexB, int count) = await MakeAnnexBAsync(fixture + ".mp4", unspecifiedProfile, includeOtherLayer);
            List<string> warnings = [];
            MediaValidationMode mode = unspecifiedProfile ? MediaValidationMode.Compatible : MediaValidationMode.Strict;
            MediaEngine engine = CreateEngine(mode, warnings.Add);

            await using ShortReadSource probe = new(annexB);
            MediaInfo info = await engine.ProbeAsync(probe);
            Assert.Equal(StreamFormats.HevcAnnexB, Assert.Single(info.Streams).Format);
            VideoStreamMetadata metadata = Assert.IsType<VideoStreamMetadata>(info.StreamMetadata[0]);
            VideoStreamConfiguration configuration = Assert.Single(metadata.Configurations);
            Assert.Equal(depth, configuration.LumaBitDepth);
            Assert.NotNull(configuration.CodecProfile?.Level);
            if (unspecifiedProfile)
            {
                Assert.Equal("Unspecified", configuration.CodecProfile?.Name);
                Assert.Contains("profile 0", Assert.Single(warnings), StringComparison.Ordinal);
                Assert.Throws<UnsupportedHevcFeatureException>(() => new HevcDecoderFactory().GetUnsupportedReason(Assert.Single(info.Streams)));
            }
            Assert.False(probe.IsDisposed);
            warnings.Clear();

            using MemoryStream pixels = new();
            await using GZipStream reference = new(File.OpenRead(fixture + ".yuv.gz"), CompressionMode.Decompress);
            await reference.CopyToAsync(pixels);
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using ShortReadSource source = new(annexB);
            int frames = 0;
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), streamIndex: 0))
            {
                Assert.False(session.CanSeek);
                while (await session.ReadFrameAsync() is VideoFrame frame)
                {
                    using (frame)
                    {
                        Assert.Null(frame.Timestamp);
                        Assert.Null(frame.Duration);
                        HevcDecoderTestInput.VerifyFrame(frame, pixels.GetBuffer().AsSpan(0, (int)pixels.Length), frames, name);
                    }
                    frames++;
                }
            }
            Assert.Equal(count, frames);
            if (unspecifiedProfile) { Assert.Contains("profile 0", Assert.Single(warnings), StringComparison.Ordinal); }
            else if (includeOtherLayer) { Assert.Contains("base layer", Assert.Single(warnings), StringComparison.Ordinal); }
            else { Assert.Empty(warnings); }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(source.IsDisposed);
        }

        [Theory]
        [InlineData("high-throughput-444p10.hevc", "High Throughput", "yuv444p10", 6, "b2cc1b3b1e44b50dd4ae2c96ebb52cea6e33b13a2629fd7f0e2bb8a01daa1053")]
        [InlineData("inter-444p14.hevc", "High Throughput", "yuv444p14", 17, "99ca66791343b9acd6062dfd338467b0707118de96aa37a1d2b0ff6db6078660")]
        [InlineData("inter-444p16.hevc", "Range Extensions", "yuv444p16", 17, "14e72f2165f5cc4986431d26908fd3c540637ddea61030321c19894bf1e8d77c")]
        [InlineData("inter-444p9.hevc", "Range Extensions", "yuv444p9", 17, "06156b353ef23bb60352a82135bc8a808edd12bc83d4625e6ff11dc5ea74d831")]
        [InlineData("inter-gray11.hevc", "Range Extensions", "gray11", 17, "ef2b1efa6ba0c157a37e88d390a948e5c5773671b805915b82c66724b7c33e3f")]
        [InlineData("inter-444p13.hevc", "Range Extensions", "yuv444p13", 17, "ececdc2f434369ec88e7f7cd33589b757b4842b41728473f940e625b6d4e74ae")]
        [InlineData("inter-444p15.hevc", "Range Extensions", "yuv444p15", 17, "723e6124c766d9ddefef6913665388118d4a0492c7f72f48ab2a6af900247453")]
        public async Task RangeExtensionsReconstructHmEncoderPictures(
            string filename, string profile, string pixelFormat, int frameCount, string expectedHash)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", filename);
            byte[] annexB = await File.ReadAllBytesAsync(path);
            MediaEngine engine = CreateEngine();
            await using ShortReadSource probe = new(annexB);
            MediaInfo info = await engine.ProbeAsync(probe);
            VideoStreamMetadata metadata = Assert.IsType<VideoStreamMetadata>(info.StreamMetadata[0]);
            VideoStreamConfiguration configuration = Assert.Single(metadata.Configurations);
            Assert.Equal(profile, configuration.CodecProfile?.Name);
            Assert.Equal(pixelFormat, configuration.PixelFormat?.Name);

            using IncrementalHash digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using ShortReadSource source = new(annexB);
            int frames = 0;
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), streamIndex: 0))
            {
                while (await session.ReadFrameAsync() is VideoFrame frame)
                {
                    using (frame)
                    {
                        for (int plane = 0; plane < frame.Planes.Count; plane++)
                        {
                            for (int row = 0; row < frame.Planes[plane].Height; row++)
                            {
                                digest.AppendData(frame.GetRow(plane, row));
                            }
                        }
                    }
                    frames++;
                }
            }
            Assert.Equal(frameCount, frames);
            Assert.Equal(expectedHash, Convert.ToHexStringLower(digest.GetHashAndReset()));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void CabacPaddingAllowsATerminalEmulationPreventionByteOnlyInVclNals()
        {
            NalPayload slice = new(new byte[] { 0x26, 1, 0x80, 0, 0, 3 });
            Assert.Equal(new byte[] { 0x26, 1, 0x80, 0, 0 }, slice.Bytes.ToArray());
            Assert.Throws<InvalidDataException>(() => new NalPayload(new byte[] { 0x42, 1, 0x80, 0, 0, 3 }));
        }

        private static MediaEngine CreateEngine(MediaValidationMode validationMode = MediaValidationMode.Strict, Action<string>? warningHandler = null) =>
            new MediaEngineBuilder()
                .AddContainer(new HevcElementaryReaderFactory())
                .AddContainer(new H264ElementaryReaderFactory())
                .AddContainer(new Mpeg2ElementaryReaderFactory())
                .AddStreamMetadataReader(new HevcStreamMetadataReader(validationMode, warningHandler))
                .AddVideoDecoder(new HevcDecoderFactory(new() { ValidationMode = validationMode, WarningHandler = warningHandler }))
                .Build();

        private static async Task<(byte[] AnnexB, int Count)> MakeAnnexBAsync(string filename, bool unspecifiedProfile, bool includeOtherLayer)
        {
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(filename));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            HevcDecoderConfiguration configuration = HevcDecoderConfiguration.Read(reader.Streams[0].Configuration);
            using MemoryStream output = new();
            output.WriteByte(0);
            output.Write(new byte[] { 0, 0, 0, 1, 0x46, 1, 0x50 });
            if (includeOtherLayer)
            {
                output.Write(new byte[] { 0, 0, 1, 0x42, 9, 0x80 });
            }
            foreach (HevcNalArray array in configuration.Arrays.Where(array => array.Type is >= 32 and <= 34))
            {
                foreach (ReadOnlyMemory<byte> unit in array.Units)
                {
                    output.Write(new byte[] { 0, 0, 0, 1 });
                    if (array.Type == 33 && unspecifiedProfile)
                    {
                        byte[] sequence = unit.ToArray();
                        sequence[3] &= 0xe0;
                        sequence[4] |= 0x80;
                        output.Write(sequence);
                    }
                    else
                    {
                        output.Write(unit.Span);
                    }
                }
            }
            int count = checked((int)reader.GetPacketCount(0));
            for (int i = 0; i < count; i++)
            {
                using MediaPacket packet = await reader.ReadPacketAtAsync(0, i);
                if (i != 0)
                {
                    output.Write(new byte[] { 0, 0, 0, 1, 0x46, 1, 0x50 });
                }
                foreach (NalPayload unit in NalPayload.ReadLengthPrefixed(packet.Data, configuration.LengthSize))
                {
                    output.Write(new byte[] { 0, 0, 1 });
                    output.Write(unit.Encoded.Span);
                }
                if (includeOtherLayer)
                {
                    output.Write(new byte[] { 0, 0, 1, 0x4e, 9, 0x80, 0, 0, 1, 0x26, 9, 0x80 });
                }
            }
            output.Write(new byte[] { 0, 0, 1, 0x48, 1, 0, 0, 1, 0x4a, 1, 0, 0 });
            return (output.ToArray(), count);
        }
    }
}

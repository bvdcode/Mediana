// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Mediana.Containers;
using Mediana.Containers.Avi;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;
using Mediana.IO;
using Mediana.Tests;

namespace Mediana.Codecs.Mpeg4Visual.Tests
{
    public class ContainerTests
    {
        [Theory]
        [InlineData("bframes", "avi", 1, 12)]
        [InlineData("bframes", "mp4", 1, 12)]
        [InlineData("fractional", "avi", 1001, 30000)]
        [InlineData("fractional", "mp4", 1001, 30000)]
        [InlineData("quarter", "avi", 1, 12)]
        [InlineData("xvid", "avi", 1, 12)]
        [InlineData("quarter", "mp4", 1, 12)]
        public Task SharedApiDecodesEveryPictureSeeksBackwardPreviewsAndEncodesWholeAndInterval(
            string name, string extension, int numerator, int denominator) =>
            Mpeg4ContainerTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data"), name, extension, new(numerator, denominator));

        [Fact]
        public async Task PackedGlobalMotionDecodesAndSeeksWithIndependentReference()
        {
            const int width = 96, height = 64, frameCount = 23;
            const int frameSize = width * height * 3 / 2;
            string root = Path.Combine(AppContext.BaseDirectory, "Data");
            byte[] pixels = new byte[frameCount * frameSize];
            await using (GZipStream reference = new(File.OpenRead(Path.Combine(root, "global-motion.yuv.gz")), CompressionMode.Decompress))
            {
                await reference.ReadExactlyAsync(pixels);
                Assert.Equal(-1, reference.ReadByte());
            }
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AviReaderFactory()).AddVideoDecoder(new Mpeg4DecoderFactory()).Build();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(root, "global-motion.avi")));
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), 0))
            {
                for (int picture = 0; picture < frameCount; picture++)
                {
                    using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                    Assert.Equal(new MediaTimestamp(picture, new(1, 24)), frame.Timestamp);
                    Mpeg4TestInput.VerifyPixels(frame, pixels.AsSpan(picture * frameSize, frameSize));
                }
                Assert.Null(await session.ReadFrameAsync());
                foreach (int picture in new[] { 19, 3, 14 })
                {
                    MediaTimestamp timestamp = new(picture, new(1, 24));
                    await session.SeekAsync(timestamp);
                    using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAtOrAfterAsync(timestamp));
                    Assert.Equal(timestamp, frame.Timestamp);
                    Mpeg4TestInput.VerifyPixels(frame, pixels.AsSpan(picture * frameSize, frameSize));
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CompatibleAviUsesItsClockOnlyForConstantInOrderPictures(bool includesB)
        {
            string root = Path.Combine(AppContext.BaseDirectory, "Data");
            byte[] original = await File.ReadAllBytesAsync(Path.Combine(root, "bframes.avi"));
            int chunkCount = includesB ? 3 : 2;
            byte[] bytes = CreateConstantClockAvi(original, chunkCount);
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using RandomAccessStreamByteSource source = new(new MemoryStream(bytes));
            await Assert.ThrowsAsync<InvalidDataException>(async () => await AviReader.OpenAsync(source, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);

            List<string> warnings = [];
            AviReaderFactory factory = new(new() { ValidationMode = MediaValidationMode.Compatible, WarningHandler = warnings.Add });
            MediaEngine engine = new MediaEngineBuilder().AddContainer(factory).AddVideoDecoder(new Mpeg4DecoderFactory()).Build();
            if (includesB)
            {
                await Assert.ThrowsAsync<InvalidDataException>(async () => await engine.OpenVideoAsync(source, allocator, new(), 0));
                Assert.Empty(warnings);
            }
            else
            {
                byte[] reference = await File.ReadAllBytesAsync(Path.Combine(root, "bframes.yuv"));
                await using VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), 0);
                int[] referencePictures = [0, 3];
                for (int index = 0; index < referencePictures.Length; index++)
                {
                    using VideoFrame frame = (await session.ReadFrameAsync())!;
                    Assert.Equal(new MediaTimestamp(index, new(1, 12)), frame.Timestamp);
                    Assert.Equal(new MediaDuration(1, new(1, 12)), frame.Duration);
                    int frameBytes = frame.Planes.Sum(plane => plane.RowBytes * plane.Height);
                    Mpeg4TestInput.VerifyPixels(frame, reference.AsSpan(referencePictures[index] * frameBytes, frameBytes));
                }
                Assert.Null(await session.ReadFrameAsync());
                MediaTimestamp target = new(1, new(1, 12));
                await session.SeekAsync(target);
                using VideoFrame repeated = (await session.ReadFrameAtOrAfterAsync(target))!;
                Assert.Equal(target, repeated.Timestamp);
                Assert.Contains("constant I/P VOP clock", Assert.Single(warnings));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static byte[] CreateConstantClockAvi(byte[] bytes, int chunkCount)
        {
            int movie = bytes.AsSpan().IndexOf("movi"u8);
            int end = movie + 4;
            for (int index = 0; index < chunkCount; index++)
            {
                Assert.True(bytes.AsSpan(end).StartsWith("00dc"u8));
                int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(end + 4));
                int picture = bytes.AsSpan(end + 8, length).IndexOf(new byte[] { 0, 0, 1, 0xb6 });
                Assert.True(picture >= 0);
                int timing = end + 8 + picture + 4;
                int mode = bytes[timing] >> 6;
                Assert.Equal(index, mode);
                Assert.Equal(0x10, bytes[timing] & 0x30);
                bytes[timing] &= 0xf0;
                end += 8 + length + (length & 1);
            }
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), end - 8);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(movie - 4), end - movie);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(bytes.AsSpan().IndexOf("avih"u8) + 24), chunkCount);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(bytes.AsSpan().IndexOf("strh"u8) + 40), chunkCount);
            return bytes[..end];
        }

        [Theory]
        [InlineData("bframes")]
        [InlineData("fractional")]
        [InlineData("quarter")]
        public async Task Mp4PresentationTimesAndTailDurationsMatchIndependentFrameMetadata(string name)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", name + ".mp4");
            using JsonDocument reference = JsonDocument.Parse(await File.ReadAllBytesAsync(path + ".frames.json"));
            string[] clock = reference.RootElement.GetProperty("streams")[0].GetProperty("time_base").GetString()!.Split('/');
            TimeBase timeBase = new(int.Parse(clock[0], CultureInfo.InvariantCulture), int.Parse(clock[1], CultureInfo.InvariantCulture));
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator, new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
            {
                List<ContainerPacketTiming> timings = [];
                for (long index = 0; index < reader.GetPacketCount(0); index++) { timings.Add(reader.GetPacketTiming(0, index)); }
                timings.Sort((a, b) => a.PresentationTime!.Value.CompareTo(b.PresentationTime!.Value));
                JsonElement frames = reference.RootElement.GetProperty("frames");
                Assert.Equal(frames.GetArrayLength(), timings.Count);
                for (int index = 0; index < timings.Count; index++)
                {
                    Assert.Equal(0, timings[index].PresentationTime!.Value.CompareTo(new(frames[index].GetProperty("pts").GetInt64(), timeBase)));
                    MediaDuration duration = timings[index].Duration!.Value;
                    Assert.Equal(0, new MediaTimestamp(duration.Value, duration.TimeBase).CompareTo(new(frames[index].GetProperty("pkt_duration").GetInt64(), timeBase)));
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}

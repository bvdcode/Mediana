// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Tests
{
    public class H264ConfigurationTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(58)]
        [InlineData(59)]
        [InlineData(60)]
        [InlineData(61)]
        [InlineData(62)]
        [InlineData(63)]
        [InlineData(4155)]
        public async Task IndexRecognizesAnnexBStartCodesAcrossBufferBoundaries(int padding)
        {
            const string file = "avc-aac.mp4";
            byte[] configuration = await ReadConfigurationAsync(file);
            (H264Configuration expectedConfiguration, byte[] nal) = await H264TestInput.ReadSliceAsync(Mp4TestData.PathFor(file), 1);
            byte[] packet = [.. new byte[padding], 0, 0, 0, 1, .. nal];
            H264ConfigurationRecord record = new(configuration, configuration.Length, configuration.Length);
            AvcParameterSets parameters = new(default);
            parameters.Add(record.ReadNal());
            Assert.Equal(1, record.ReadPictureCount());
            parameters.Add(record.ReadNal());
            using AvcHeaderProbe probe = new(ReadAsync, new(1 << 20));
            H264SliceTiming actual = await probe.ReadAsync(0, packet.Length, true, parameters, default);
            H264BitReader bits = H264Nal.Payload(nal, H264Nal.Type(nal));
            H264SliceHeader expected = H264SliceHeaderReader.Read(ref bits, expectedConfiguration, nal[0]);
            Assert.Equal(new H264SliceTiming(expected), actual);

            async ValueTask ReadAsync(long offset, Memory<byte> destination, CancellationToken token)
            {
                await Task.Yield();
                token.ThrowIfCancellationRequested();
                packet.AsMemory(checked((int)offset), destination.Length).CopyTo(destination);
            }
        }

        [Fact]
        public async Task RepeatedOpeningParameterSetsReuseOnlyTheActiveConfiguration()
        {
            byte[] bytes = await ReadConfigurationAsync("avc-aac.mp4");
            H264ConfigurationRecord record = new(bytes, bytes.Length, bytes.Length);
            Assert.Equal(1, record.SequenceCount);
            byte[] sequence = record.ReadNal().ToArray();
            Assert.Equal(1, record.ReadPictureCount());
            byte[] picture = record.ReadNal().ToArray();
            AvcParameterSets parameters = new(bytes);
            parameters.SaveOpening();
            H264Configuration opening = parameters.Configuration;
            parameters.BeginPacket();
            parameters.Add(sequence);
            parameters.Add(picture);
            Assert.Same(opening, parameters.Configuration);

            byte[] replacement = sequence.ToArray();
            replacement[3] = 31;
            Assert.NotEqual(sequence[3], replacement[3]);
            parameters.Add(replacement);
            Assert.NotSame(opening, parameters.Configuration);
            parameters.BeginPacket();
            parameters.Add(sequence);
            parameters.Add(picture);
            Assert.Equal(Assert.Single(opening.Sequences.Values), Assert.Single(parameters.Configuration.Sequences.Values));
            Assert.Equal(Assert.Single(opening.Pictures.Values), Assert.Single(parameters.Configuration.Pictures.Values));
        }

        [Theory]
        [InlineData("avc-tail.mov", 66, 80, 48, false)]
        [InlineData("avc-aac.mp4", 100, 64, 48, true)]
        public async Task ParsesRealAvcConfiguration(string file, int profile, int width, int height, bool cabac)
        {
            byte[] configuration = await ReadConfigurationAsync(file);
            H264Configuration parsed = H264Configuration.Parse(configuration);
            H264SequenceParameterSet sequence = Assert.Single(parsed.Sequences.Values);
            H264PictureParameterSet picture = Assert.Single(parsed.Pictures.Values);
            Assert.Equal(4, parsed.LengthSize);
            Assert.Equal(profile, sequence.Profile);
            Assert.Equal(width, sequence.Width);
            Assert.Equal(height, sequence.Height);
            Assert.Equal(8, sequence.LumaBitDepth);
            Assert.Equal(8, sequence.ChromaBitDepth);
            Assert.Equal(1, sequence.ChromaFormat);
            Assert.True(sequence.FrameMbsOnly);
            Assert.Equal(sequence.Id, picture.SequenceId);
            Assert.Equal(cabac, picture.Cabac);
        }

        [Fact]
        public async Task PreservesRealBaselineVuiMetadata()
        {
            H264Configuration configuration = H264Configuration.Parse(await ReadConfigurationAsync("avc-tail.mov"));
            H264SequenceParameterSet sequence = Assert.Single(configuration.Sequences.Values);
            H264VuiParameters vui = Assert.IsType<H264VuiParameters>(sequence.Vui);
            Assert.Equal(1, vui.AspectRatioWidth);
            Assert.Equal(1, vui.AspectRatioHeight);
            Assert.Equal(1u, vui.UnitsInTick);
            Assert.Equal(10u, vui.TimeScale);
            Assert.Equal(0, vui.MaxReorderFrames);
            Assert.Equal(3, vui.MaxDecodedFrameBuffering);
            Assert.False(vui.FullRange);
            Assert.Equal(2, vui.ColorPrimaries);
            Assert.Equal(2, vui.TransferCharacteristics);
            Assert.Equal(2, vui.MatrixCoefficients);
        }

        [Fact]
        public async Task RejectsTruncatedConfigurationsAndReservedLengthSize()
        {
            byte[] configuration = await ReadConfigurationAsync("avc-tail.mov");
            for (int length = 0; length < configuration.Length; length++)
            {
                byte[] truncated = configuration[..length];
                Assert.Throws<InvalidDataException>(() => H264Configuration.Parse(truncated));
            }
            configuration[4] = 0xFE;
            Assert.Throws<InvalidDataException>(() => H264Configuration.Parse(configuration));
        }

        [Fact]
        public void SliceTimingUsesTheParameterSetsOfEachConfiguration()
        {
            byte[] bytes = H264MetadataTestInput.Configuration(
                [H264MetadataTestInput.Sequence(3), H264MetadataTestInput.Sequence(27, widthMbs: 5)],
                [H264MetadataTestInput.Picture(19, 3)]);
            H264Configuration original = H264Configuration.Parse(bytes);
            Assert.Throws<InvalidDataException>(() => ReadTiming(original, 0));
            H264Configuration resized = original.WithParameterSet(H264MetadataTestInput.Sequence(3, widthMbs: 6), H264HeaderLimits.Default);
            H264Configuration redirected = resized.WithParameterSet(H264MetadataTestInput.Picture(19, 27), H264HeaderLimits.Default);
            H264Configuration multiple = redirected.WithParameterSet(H264MetadataTestInput.Picture(0, 3), H264HeaderLimits.Default);
            Assert.Equal(96, ReadTiming(multiple, 0).Sequence.Width);
            Assert.Equal(80, ReadTiming(multiple, 19).Sequence.Width);
            Assert.Equal(80, ReadTiming(redirected.WithLengthSize(2), 19).Sequence.Width);
            Assert.Throws<InvalidDataException>(() => ReadTiming(redirected, 0));
            Assert.Equal(96, ReadTiming(resized, 19).Sequence.Width);
            Assert.Equal(64, ReadTiming(original, 19).Sequence.Width);

            static H264SliceTiming ReadTiming(H264Configuration configuration, int id)
            {
                H264BitReader bits = new(H264TestBits.Rbsp($"1 011 {H264TestBits.Ue(id)} 0000 1 0000 00 1 010"));
                return H264SliceHeaderReader.ReadTiming(ref bits, configuration, 0x65);
            }
        }

        [Fact]
        public async Task ReplacesInBandParameterSetsWithoutGrowingRepeatedConfigurationOrMutatingPriorState()
        {
            byte[] data = await ReadConfigurationAsync("avc-tail.mov");
            H264DecoderOptions options = new() { MaxConfigurationBytes = data.Length };
            H264Configuration original = H264Configuration.Parse(data, options.HeaderLimits);
            int sequenceLength = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(6));
            byte[] sequence = data.AsSpan(8, sequenceLength).ToArray();
            int pictureStart = 8 + sequenceLength + 1;
            int pictureLength = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(pictureStart));
            byte[] picture = data.AsSpan(pictureStart + 2, pictureLength).ToArray();
            H264Configuration updated = original;
            for (int index = 0; index < 100; index++)
            {
                updated = updated.WithParameterSet(sequence, options.HeaderLimits).WithParameterSet(picture, options.HeaderLimits);
            }
            Assert.Equal(original.Sequences[0], updated.Sequences[0]);
            Assert.Equal(original.Pictures[0], updated.Pictures[0]);
            Assert.Throws<NotSupportedException>(() => updated.WithParameterSet(sequence,
                (options with { MaxConfigurationBytes = data.Length - 1 }).HeaderLimits));
            Assert.Throws<NotSupportedException>(() => updated.WithParameterSet(picture,
                (options with { MaxParameterSetBytes = 2 }).HeaderLimits));
            Assert.Throws<InvalidDataException>(() => updated.WithParameterSet(sequence.AsSpan(0, sequence.Length - 1), options.HeaderLimits));
            byte[] replacement = await ReadConfigurationAsync("avc-weighted.mp4");
            int replacementLength = BinaryPrimitives.ReadUInt16BigEndian(replacement.AsSpan(6));
            H264Configuration changed = updated.WithParameterSet(replacement.AsSpan(8, replacementLength), H264HeaderLimits.Default);
            Assert.Equal(80, original.Sequences[0].Width);
            Assert.Equal(94, changed.Sequences[0].Width);
            Assert.Single(changed.Sequences);
            Assert.Single(changed.Pictures);
        }

        [Theory]
        [InlineData("avc-tail.mov", 1, false)]
        [InlineData("avc-cabac-8x8-0.mp4", 8, true)]
        public async Task CompatibleDecoderReportsPpsZeroPaddingAndPreservesThePicture(string file, int paddingBytes, bool transform8x8)
        {
            (EncodedStreamInfo stream, byte[][] packets) = await H264DecoderTests.InputAsync(file);
            byte[] original = stream.Configuration.ToArray();
            int lengthOffset = 9 + BinaryPrimitives.ReadUInt16BigEndian(original.AsSpan(6));
            int length = BinaryPrimitives.ReadUInt16BigEndian(original.AsSpan(lengthOffset));
            int end = lengthOffset + 2 + length;
            byte[] padded = [.. original.AsSpan(0, end), .. new byte[paddingBytes], .. original.AsSpan(end)];
            BinaryPrimitives.WriteUInt16BigEndian(padded.AsSpan(lengthOffset), (ushort)(length + paddingBytes));
            H264Configuration cleanConfiguration = H264Configuration.Parse(original);
            H264Configuration recoveredConfiguration = H264Configuration.Parse(padded);
            H264PictureParameterSet picture = Assert.Single(recoveredConfiguration.Pictures.Values);
            Assert.Equal(Assert.Single(cleanConfiguration.Pictures.Values), picture);
            Assert.Equal(transform8x8, picture.Transform8x8);
            Assert.True(recoveredConfiguration.RecoveredPpsZeroPadding);
            H264DecoderOptions strict = new() { ValidationMode = MediaValidationMode.Strict };
            Assert.Throws<InvalidDataException>(() => H264Configuration.Parse(padded, strict.HeaderLimits));
            Assert.True(cleanConfiguration.WithParameterSet(padded.AsSpan(lengthOffset + 2, length + paddingBytes), H264HeaderLimits.Default)
                .WithLengthSize(4).RecoveredPpsZeroPadding);
            byte[] invalid = [.. padded];
            invalid[end + paddingBytes - 1] = 1;
            Assert.Throws<InvalidDataException>(() => H264Configuration.Parse(invalid));

            EncodedStreamInfo compatibleStream = new(stream.StreamIndex, stream.Kind, stream.CodecId, stream.Format, stream.TimeBase, padded);
            MediaBufferAllocator allocator = new(1024 * 1024);
            List<string> warnings = [];
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new H264DecoderFactory(null, warnings.Add).Create(compatibleStream, allocator);
            using MediaPacket packet = H264DecoderTests.Packet(allocator, packets[0]);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
            decoder.CompleteInput();
            using VideoFrame decoded = decoder.Receive().Value;
            using IMediaCodec<MediaPacket, VideoFrame> clean = new H264DecoderFactory().Create(stream, allocator);
            Assert.Equal(CodecInputStatus.Accepted, clean.TrySend(packet));
            clean.CompleteInput();
            using VideoFrame expected = clean.Receive().Value;
            for (int plane = 0; plane < expected.Planes.Count; plane++)
            {
                for (int row = 0; row < expected.Planes[plane].Height; row++)
                {
                    Assert.True(expected.GetRow(plane, row).SequenceEqual(decoded.GetRow(plane, row)));
                }
            }
            Assert.Equal(H264PictureParser.PaddingWarning, Assert.Single(warnings));
        }

        [Fact]
        public async Task LimitsConfigurationParameterSetAndPictureSizes()
        {
            byte[] configuration = await ReadConfigurationAsync("avc-tail.mov");
            Assert.Throws<NotSupportedException>(() => H264Configuration.Parse(configuration,
                (new H264DecoderOptions { MaxConfigurationBytes = 8 }).HeaderLimits));
            Assert.Throws<NotSupportedException>(() => H264Configuration.Parse(configuration,
                (new H264DecoderOptions { MaxParameterSetBytes = 2 }).HeaderLimits));
            Assert.Throws<NotSupportedException>(() => H264Configuration.Parse(configuration,
                (new H264DecoderOptions { MaxPicturePixels = 16 }).HeaderLimits));
        }

        private static async Task<byte[]> ReadConfigurationAsync(string name)
        {
            await using TrackingRandomAccessSource source = new(await Mp4TestData.ReadAsync(name));
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            return reader.Streams[0].Configuration.ToArray();
        }
    }
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Text;
using Mediana.Codecs.Tiff;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Images.Dicom;
using Mediana.Images.Metadata;

namespace Mediana.Codecs.Raster.Tests
{
    public class DicomDecoderTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task SignedStoredBitsRescaleAndWindowAfterUndefinedLengthSequence(bool explicitVr)
        {
            byte[] pixels = [0xfe, 0x0f, 0xff, 0x0f, 0, 0, 1, 0xa0, 2, 0];
            byte[] input = Image(explicitVr, "MONOCHROME2", 5, 16, pixels, attributes: [
                (0x00280101, "US", Us(12)), (0x00280102, "US", Us(11)), (0x00280103, "US", Us(1)),
                (0x00281050, "DS", Text("0\\32")), (0x00281051, "DS", Text("5\\64")),
                (0x00281052, "DS", Text("-1")), (0x00281053, "DS", Text("2"))
            ], sequence: true);
            DicomImageDecoder decoder = new();
            ImageDecodeContext context = new([decoder]);
            MediaBufferAllocator allocator = new(20);
            Assert.False(decoder.CanDecode(input.AsSpan(0, 131)));
            Assert.True(decoder.CanDecode(input.AsSpan(0, 132)));
            using (VideoFrame frame = await context.DecodeAsync(input, new(), allocator))
            {
                Assert.Equal(5, frame.Format.Width);
                Assert.Equal(VideoColorInfo.Srgb, frame.Format.Color);
                Assert.Equal(Rgba(0, 0, 96, 223, 255), frame.Data.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            ImageInfo info = await decoder.ReadInfoAsync(input);
            Assert.Equal("dicom", info.FormatId);
            Assert.Equal(5, info.Width);
            Assert.Equal(1, info.Height);
        }

        [Fact]
        public void OpeningFrameUsesMonochromePolarityAndPixelSpacing()
        {
            byte[] input = Image(true, "MONOCHROME1", 3, 8, [0, 127, 255, 1, 2, 3], attributes: [
                (0x00280008, "IS", Text("2")), (0x00280030, "DS", Text("5E-1\\0.25"))
            ]);
            DicomImageDecoder decoder = new();
            MediaBufferAllocator allocator = new(12);
            using VideoFrame frame = decoder.Decode(input, new(), allocator);
            Assert.Equal(new SampleAspectRatio(1, 2), frame.Format.SampleAspectRatio);
            Assert.Equal(Rgba(255, 128, 0), frame.Data.ToArray());
            Assert.Throws<NotSupportedException>(() => decoder.Decode(input, new() { PageIndex = 1 }, allocator));
        }

        [Fact]
        public async Task TiffPreambleWithAnOutOfBoundsDirectoryDoesNotInterfereWithDicomRecognition()
        {
            byte[] input = Image(true, "MONOCHROME2", 2, 8, [0, 254]);
            "II*\0"u8.CopyTo(input);
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(4), (uint)input.Length);
            TiffImageDecoder tiff = new();
            DicomImageDecoder dicom = new();
            TiffImageMetadataReader inspector = new();
            Assert.False(inspector.CanRead(input.AsSpan(0, inspector.ProbeLength), input.Length));
            ImageDecodeContext context = new([tiff, dicom]);
            using VideoFrame preview = await context.DecodeAsync(input, new(), new(8));
            Assert.Equal(Rgba(0, 254), preview.Data.ToArray());
        }

        [Theory]
        [InlineData("LINEAR", "1", 0, 255, 255)]
        [InlineData("LINEAR_EXACT", "2", 0, 128, 255)]
        [InlineData("SIGMOID", "2", 30, 128, 225)]
        public void AppliesDeclaredWindowFunctionAndSkipsValueFieldPadding(string function, string width,
            byte first, byte center, byte last)
        {
            byte[] input = Image(true, "MONOCHROME2", 3, 8, [127, 128, 129, 0], attributes: [
                (0x00281050, "DS", Text("128")), (0x00281051, "DS", Text(width)), (0x00281056, "CS", Text(function))
            ]);
            using VideoFrame frame = new DicomImageDecoder().Decode(input, new(), new(12));
            Assert.Equal(Rgba(first, center, last), frame.Data.ToArray());
        }

        [Fact]
        public void MonochromePaddingRangeIsRenderedAsBackground()
        {
            byte[] input = Image(true, "MONOCHROME1", 4, 8, [250, 253, 255, 128], attributes: [
                (0x00280120, "US", Us(255)), (0x00280121, "US", Us(250))
            ]);
            using VideoFrame frame = new DicomImageDecoder().Decode(input, new(), new(16));
            Assert.Equal(Rgba(0, 0, 0, 127), frame.Data.ToArray());
        }

        [Fact]
        public void RejectsUnsupportedTransferSyntaxAndTruncatedOrExcessPixelDataWithoutLeaking()
        {
            DicomImageDecoder decoder = new();
            MediaBufferAllocator allocator = new(12);
            byte[] input = Image(true, "MONOCHROME2", 3, 8, [127, 128, 129, 0]);
            byte[] compressed = Image(true, "MONOCHROME2", 3, 8, [127, 128, 129, 0], syntax: "1.2.840.10008.1.2.4.90");
            byte[] excess = Image(true, "MONOCHROME2", 3, 8, [127, 128, 129, 0, 0, 0]);
            byte[] unpairedWindow = Image(true, "MONOCHROME2", 3, 8, [127, 128, 129, 0], attributes: [
                (0x00281050, "DS", Text("128"))
            ]);
            Assert.Throws<NotSupportedException>(() => decoder.Decode(compressed, new(), allocator));
            Assert.Throws<InvalidDataException>(() => decoder.Decode(input[..^1], new(), allocator));
            Assert.Throws<InvalidDataException>(() => decoder.Decode(excess, new(), allocator));
            Assert.Throws<InvalidDataException>(() => decoder.Decode(unpairedWindow, new(), allocator));
            Assert.Throws<InvalidDataException>(() => decoder.Decode(input, new() { MaximumPixels = 2 }, allocator));
            Assert.Throws<OperationCanceledException>(() => decoder.Decode(input, new(), allocator, new(true)));
            Assert.Throws<MediaMemoryLimitException>(() => decoder.Decode(input, new(), new(11)));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static byte[] Image(bool explicitVr, string photometric, int width, int bits, byte[] samples,
            IEnumerable<(uint Tag, string Vr, byte[] Value)>? attributes = null, string? syntax = null, bool sequence = false)
        {
            syntax ??= explicitVr ? "1.2.840.10008.1.2.1" : "1.2.840.10008.1.2";
            List<byte> output = [.. new byte[128], .. "DICM"u8];
            Element(output, true, 0x00020010, "UI", Text(syntax, 0));
            if (sequence)
            {
                Header(output, explicitVr, 0x00081110, "SQ", uint.MaxValue);
                Header(output, false, 0xfffee000, string.Empty, 0);
                Header(output, false, 0xfffee000, string.Empty, uint.MaxValue);
                Element(output, explicitVr, 0x00081150, "UI", Text("1.2.3", 0));
                Header(output, false, 0xfffee00d, string.Empty, 0);
                Header(output, false, 0xfffee0dd, string.Empty, 0);
            }

            SortedDictionary<uint, (string Vr, byte[] Value)> values = new()
            {
                [0x00280002] = ("US", Us(1)),
                [0x00280004] = ("CS", Text(photometric)),
                [0x00280010] = ("US", Us(1)),
                [0x00280011] = ("US", Us(width)),
                [0x00280100] = ("US", Us(bits)),
                [0x00280101] = ("US", Us(bits)),
                [0x00280102] = ("US", Us(bits - 1)),
                [0x00280103] = ("US", Us(0))
            };
            foreach ((uint tag, string vr, byte[] value) in attributes ?? []) { values[tag] = (vr, value); }
            foreach ((uint tag, (string vr, byte[] value)) in values) { Element(output, explicitVr, tag, vr, value); }
            Element(output, explicitVr, 0x7fe00010, bits == 8 ? "OB" : "OW", samples);
            return output.ToArray();
        }

        private static void Element(List<byte> output, bool explicitVr, uint tag, string vr, byte[] value)
        {
            Header(output, explicitVr, tag, vr, (uint)value.Length);
            output.AddRange(value);
        }

        private static void Header(List<byte> output, bool explicitVr, uint tag, string vr, uint length)
        {
            output.AddRange(Us((int)(tag >> 16)));
            output.AddRange(Us((ushort)tag));
            if (explicitVr)
            {
                output.AddRange(Encoding.ASCII.GetBytes(vr));
                if (vr is not ("SQ" or "OB" or "OW"))
                {
                    output.AddRange(Us((int)length));
                    return;
                }
                output.AddRange([0, 0]);
            }
            byte[] size = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(size, length);
            output.AddRange(size);
        }

        private static byte[] Us(int value) => [(byte)value, (byte)(value >> 8)];

        private static byte[] Text(string value, byte padding = 32) => (value.Length & 1) == 0
            ? Encoding.ASCII.GetBytes(value) : [.. Encoding.ASCII.GetBytes(value), padding];

        private static byte[] Rgba(params byte[] grayscale) =>
            grayscale.SelectMany(value => new byte[] { value, value, value, 255 }).ToArray();
    }
}

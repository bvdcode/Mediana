// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Jpeg;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Images.Dicom;
using Mediana.Images.Insta360;
using Mediana.Images.Metadata;
using Mediana.Images.Xcf;

namespace Mediana.NativeTests
{
    internal static class NativeSpecializedPreviewTests
    {
        internal static async Task RunAsync(string root)
        {
            JpegImageDecoder jpeg = new();
            ImageDecodeContext registry = new([
                new Insta360JpegImageDecoder(jpeg), new PsdThumbnailImageDecoder(),
                new DicomImageDecoder(), new XcfImageDecoder()
            ]);
            MediaBufferAllocator allocator = new(256 * 1024);
            byte[] jpegInput = await File.ReadAllBytesAsync(Path.Combine(root, "metadata-preview.jpg"));
            using (VideoFrame reference = await jpeg.DecodeAsync(jpegInput, new(), allocator))
            {
                await VerifyAsync("metadata-preview.insp", 7, 5, reference.Data);
                await VerifyAsync("metadata-reference.psd", 7, 5, reference.Data);
            }
            await VerifyAsync("dicom-monochrome8.dcm", 2, 1, new byte[] { 0, 0, 0, 255, 254, 254, 254, 255 });
            byte[] xcfReference = await File.ReadAllBytesAsync(Path.Combine(root, "xcf-modern.rgba"));
            await VerifyAsync("xcf-modern-rle.xcf", 67, 5, xcfReference);
            if (allocator.AllocatedBytes != 0)
            {
                throw new InvalidDataException("Specialized preview decoding retained storage.");
            }
            Console.WriteLine("PASS specialized previews: Insta360 JPEG, PSD, DICOM and XCF.");

            async Task VerifyAsync(string name, int width, int height, ReadOnlyMemory<byte> pixels)
            {
                byte[] encoded = await File.ReadAllBytesAsync(Path.Combine(root, name));
                using VideoFrame frame = await registry.DecodeAsync(encoded, new(), allocator);
                if (frame.Format.Width != width || frame.Format.Height != height || !frame.Data.Span.SequenceEqual(pixels.Span))
                {
                    throw new InvalidDataException("Specialized preview differs from its reference: " + name);
                }
            }
        }
    }
}

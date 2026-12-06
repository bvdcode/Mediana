// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;

namespace Mediana.Images.Dicom
{
    /// <summary>Reads the opening monochrome frame of a DICOM Part 10 image with native little-endian pixel data.</summary>
    public class DicomImageDecoder : ISynchronousImageDecoder, IImageInfoReader
    {
        public string ImplementationId => "dicom.managed.image";
        public int ProbeLength => DicomImage.HeaderLength;
        public ImageDecoderFeatures Features => ImageDecoderFeatures.SingleImage;

        public bool CanDecode(ReadOnlySpan<byte> prefix, long? encodedLength = null) => DicomImage.HasSignature(prefix);

        public ValueTask<ImageInfo> ReadInfoAsync(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken = default)
        {
            DicomImage image = DicomImage.Read(encoded, cancellationToken);
            return ValueTask.FromResult(new ImageInfo("dicom", image.Width, image.Height, ImageDimensionUnit.Pixels,
                metadata: new("image", [new("dicom", "transfer_syntax", image.TransferSyntax),
                    new("dicom", "photometric_interpretation", image.PhotometricInterpretation),
                    new("dicom", "declared_frame_count", image.FrameCount), new("dicom", "bits_allocated", image.BitsAllocated),
                    new("dicom", "bits_stored", image.BitsStored)])));
        }

        public ValueTask<VideoFrame> DecodeAsync(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Decode(encoded, request, allocator, cancellationToken));

        public VideoFrame Decode(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(allocator);
            request.Validate(Features);
            DicomImage image = DicomImage.Read(encoded, cancellationToken);
            long pixelCount = (long)image.Width * image.Height;
            if (pixelCount > request.MaximumPixels.GetValueOrDefault(int.MaxValue) || pixelCount > Array.MaxLength / 4)
            {
                throw new InvalidDataException("DICOM dimensions exceed the output pixel limit.");
            }

            ReadOnlySpan<byte> source = image.FirstMonochromeFrame();
            DicomGrayscale grayscale = DicomGrayscale.Create(image);
            (int minimumPadding, int maximumPadding) = image.Padding();
            VideoFormat format = new(image.Width, image.Height, VideoPixelFormat.Rgba32, VideoColorInfo.Srgb, image.AspectRatio);
            PlaneLayout[] layout = format.CreateTightLayout();
            using WritableMediaBuffer output = allocator.Allocate((int)layout[0].EndOffset);
            WritePixels(image, source, output.Span, grayscale, minimumPadding, maximumPadding, cancellationToken);
            using MediaBuffer pixels = output.Publish();
            return new(format, pixels, layout);
        }

        private static void WritePixels(DicomImage image, ReadOnlySpan<byte> source, Span<byte> output, DicomGrayscale grayscale,
            int minimumPadding, int maximumPadding, CancellationToken token)
        {
            int bytes = image.BitsAllocated / 8, mask = image.Mask;
            int sign = image.Signed ? 1 << (image.BitsStored - 1) : 0;
            int samples = source.Length / bytes;
            for (int i = 0; i < samples; i++)
            {
                if ((i & 1023) == 0) { token.ThrowIfCancellationRequested(); }
                int value = (bytes == 1 ? source[i] : BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(i * 2, 2))) & mask;
                int sample = (value ^ sign) - sign;
                uint color = sample >= minimumPadding && sample <= maximumPadding ? 0xff000000U : grayscale.Pixel(sample);
                BinaryPrimitives.WriteUInt32LittleEndian(output.Slice(i * 4, 4), color);
            }
            token.ThrowIfCancellationRequested();
        }
    }
}

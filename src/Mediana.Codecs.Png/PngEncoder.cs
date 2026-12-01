// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Codecs.Png
{
    public static partial class PngEncoder
    {
        private const int CompressionInputBytes = 16 * 1024;
        private const int HeaderBytes = 8 + 25 + 13 + 21;
        private const int ContainerBytes = HeaderBytes + 12 + 12;
        private const int BilevelPaletteBytes = 12 + 6;
        private static readonly VideoColorInfo Srgb = new(ColorPrimaries.Bt709, TransferFunction.Srgb,
            MatrixCoefficients.Rgb, ColorRange.Full, ChromaLocation.Unspecified);

        /// <summary>Encodes straight RGBA32 or packed black and white sRGB pixels as a non-interlaced PNG using BCL zlib compression.
        /// Requires a known sample aspect ratio, stored as pHYs. Borrows input; returns an independent owned buffer.
        /// The allocation budget counts the complete reserved output array, including unused compression capacity.
        /// Compression workspace and object overhead are outside that budget.</summary>
        public static MediaBuffer Encode(VideoFrame input, MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            SampleAspectRatio aspectRatio = ValidateInput(input, cancellationToken);
            long filteredBytes = checked(((long)input.Planes[0].RowBytes + 1) * input.Format.Height);
            int compressedCapacity = checked((int)ZLibEncoder.GetMaxCompressedLength(filteredBytes));
            int headers = ContainerBytes + (input.Format.PixelFormat == VideoPixelFormat.Bilevel1 ? BilevelPaletteBytes : 0);
            using WritableMediaBuffer writable = allocator.Allocate(checked(compressedCapacity + headers));
            int offset = WriteHeaders(writable.Memory.Span, input.Format, aspectRatio, cancellationToken);
            "IDAT"u8.CopyTo(writable.Memory.Span.Slice(offset + 4, 4));
            int compressedLength = 0;
            using (ZLibEncoder compressor = new())
            {
                Span<byte> destination = writable.Memory.Span.Slice(offset + 8, compressedCapacity);
                ReadOnlySpan<byte> filter = [0];
                for (int row = 0; row < input.Format.Height; row++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    compressedLength += Compress(compressor, filter, destination[compressedLength..], false);
                    ReadOnlySpan<byte> pixels = input.GetRow(0, row);
                    while (!pixels.IsEmpty)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        int count = Math.Min(pixels.Length, CompressionInputBytes);
                        compressedLength += Compress(compressor, pixels[..count], destination[compressedLength..], false);
                        pixels = pixels[count..];
                    }
                }
                cancellationToken.ThrowIfCancellationRequested();
                compressedLength += Compress(compressor, [], destination[compressedLength..], true);
            }
            PngChunk.Finish(writable.Memory.Span.Slice(offset), compressedLength, cancellationToken);
            offset += compressedLength + 12;
            offset += PngChunk.Write(writable.Memory.Span.Slice(offset), "IEND"u8, [], cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            using MediaBuffer complete = writable.Publish();
            return complete.Slice(0, offset);
        }

        private static int Compress(ZLibEncoder compressor, ReadOnlySpan<byte> source, Span<byte> destination, bool final)
        {
            OperationStatus status = compressor.Compress(source, destination, out int consumed, out int written, final);
            if (status != OperationStatus.Done || consumed != source.Length)
            {
                throw new InvalidOperationException("The PNG compressor exceeded its output capacity.");
            }
            return written;
        }

        private static SampleAspectRatio ValidateInput(VideoFrame input, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(input);
            cancellationToken.ThrowIfCancellationRequested();
            if ((input.Format.PixelFormat != VideoPixelFormat.Rgba32 && input.Format.PixelFormat != VideoPixelFormat.Bilevel1) ||
                input.Format.GetColorInterpretation() != Srgb)
            {
                throw new NotSupportedException("PNG encoding requires straight RGBA32 or packed black and white pixels in full-range sRGB.");
            }
            return input.Format.SampleAspectRatio
                ?? throw new NotSupportedException("PNG encoding requires a known sample aspect ratio.");
        }

        private static int WriteHeaders(Span<byte> output, VideoFormat format, SampleAspectRatio aspectRatio,
            CancellationToken cancellationToken)
        {
            ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
            signature.CopyTo(output);
            Span<byte> header = stackalloc byte[13];
            BinaryPrimitives.WriteInt32BigEndian(header, format.Width);
            BinaryPrimitives.WriteInt32BigEndian(header.Slice(4), format.Height);
            bool bilevel = format.PixelFormat == VideoPixelFormat.Bilevel1;
            header[8] = bilevel ? (byte)1 : (byte)8;
            header[9] = bilevel ? (byte)3 : (byte)6;
            header.Slice(10).Clear();
            int offset = 8 + PngChunk.Write(output.Slice(8), "IHDR"u8, header, cancellationToken);
            offset += PngChunk.Write(output.Slice(offset), "sRGB"u8, [0], cancellationToken);
            Span<byte> physical = stackalloc byte[9];
            BinaryPrimitives.WriteInt32BigEndian(physical, aspectRatio.Denominator);
            BinaryPrimitives.WriteInt32BigEndian(physical.Slice(4), aspectRatio.Numerator);
            physical[8] = 0;
            offset += PngChunk.Write(output.Slice(offset), "pHYs"u8, physical, cancellationToken);
            if (bilevel)
            {
                offset += PngChunk.Write(output.Slice(offset), "PLTE"u8, [255, 255, 255, 0, 0, 0], cancellationToken);
            }
            return offset;
        }
    }
}

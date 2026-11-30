// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;

namespace Mediana.Codecs.Bmp
{
    /// <summary>Decodes a standalone EMF containing one full-canvas SRCCOPY DIB at its original size.</summary>
    public class EmfImageDecoder : ISynchronousImageDecoder, IImageInfoReader
    {
        private const int HeaderType = 1, EofType = 14, StretchDibitsType = 81;
        private const int MinimumHeaderBytes = 88, StretchDibitsBytes = 80, EofBytes = 20;
        private const int SourceCopy = 0x00cc0020;

        public string ImplementationId => "emf.managed.image";
        public int ProbeLength => 44;
        public ImageDecoderFeatures Features => ImageDecoderFeatures.SingleImage;

        public bool CanDecode(ReadOnlySpan<byte> prefix, long? encodedLength = null) =>
            prefix.Length >= ProbeLength && Int32(prefix, 0) == HeaderType
            && Int32(prefix, 4) >= MinimumHeaderBytes && prefix.Slice(40, 4).SequenceEqual(" EMF"u8);

        public ValueTask<ImageInfo> ReadInfoAsync(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DibImage bitmap = ReadBitmap(encoded);
            return ValueTask.FromResult(BmpImageDecoder.Inspect(bitmap, "emf"));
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
            cancellationToken.ThrowIfCancellationRequested();
            return BmpImageDecoder.DecodeDib(ReadBitmap(encoded), request, allocator, cancellationToken);
        }

        private DibImage ReadBitmap(ReadOnlyMemory<byte> encoded)
        {
            ReadOnlySpan<byte> data = encoded.Span;
            if (!CanDecode(data) || data.Length < MinimumHeaderBytes
                || Int32(data, 48) != data.Length || Int32(data, 44) != 0x10000)
            { throw new InvalidDataException("Invalid EMF header, version or file length."); }

            int headerBytes = Int32(data, 4);
            ValidateRecord(headerBytes, MinimumHeaderBytes, data.Length);
            ReadOnlySpan<byte> records = data[headerBytes..];
            if (records.Length < 8) { throw new InvalidDataException("EMF has no records after its header."); }
            if (Int32(data, 52) != 3 || Int32(records, 0) != StretchDibitsType)
            { throw new NotSupportedException("EMF rendering requires a single EMR_STRETCHDIBITS record followed by EMR_EOF."); }

            int recordBytes = Int32(records, 4);
            ValidateRecord(recordBytes, StretchDibitsBytes, records.Length);
            ReadOnlySpan<byte> eof = records[recordBytes..];
            if (eof.Length != EofBytes || Int32(eof, 0) != EofType || Int32(eof, 4) != EofBytes
                || Int32(eof, 8) != 0 || Int32(eof, 16) != EofBytes)
            { throw new InvalidDataException("Invalid EMF end record."); }

            int infoOffset = Int32(records, 48), infoBytes = Int32(records, 52);
            int bitsOffset = Int32(records, 56), bitsBytes = Int32(records, 60);
            if (infoOffset < StretchDibitsBytes || infoBytes < 40 || infoOffset > recordBytes - infoBytes
                || bitsOffset < infoOffset + infoBytes || bitsBytes <= 0 || bitsOffset > recordBytes - bitsBytes)
            { throw new InvalidDataException("EMF bitmap information or pixels exceed the drawing record."); }

            if (Int32(records, 64) != 0 || Int32(records, 68) != SourceCopy)
            { throw new NotSupportedException("EMF requires DIB_RGB_COLORS and SRCCOPY."); }

            DibImage bitmap = new(encoded.Slice(headerBytes + infoOffset, bitsOffset - infoOffset + bitsBytes), bitsOffset - infoOffset, false);
            if (bitmap.PaletteOffset + bitmap.PaletteCount * bitmap.PaletteStride > infoBytes)
            { throw new InvalidDataException("EMF bitmap header or palette exceeds its declared extent."); }
            if (bitmap.Compression != 0 || bitmap.Depth is not (24 or 32))
            { throw new NotSupportedException("EMF requires an uncompressed 24- or 32-bit DIB."); }
            if (Int32(records, 32) != 0 || Int32(records, 36) != 0
                || Int32(records, 40) != bitmap.Width || Int32(records, 44) != bitmap.Height
                || Int32(records, 72) != bitmap.Width || Int32(records, 76) != bitmap.Height
                || Int32(records, 24) != Int32(data, 8) || Int32(records, 28) != Int32(data, 12)
                || (long)Int32(data, 16) - Int32(data, 8) + 1 != bitmap.Width
                || (long)Int32(data, 20) - Int32(data, 12) + 1 != bitmap.Height)
            { throw new NotSupportedException("EMF drawing does not copy the full bitmap to the full canvas at original size."); }

            long rowBytes = ((long)bitmap.Width * bitmap.Depth + 31) / 32 * 4;
            if (rowBytes > bitsBytes || rowBytes * bitmap.Height != bitsBytes) { throw new InvalidDataException("EMF pixel length disagrees with its DIB."); }
            return bitmap;
        }

        private static void ValidateRecord(int size, int minimum, int remaining)
        {
            if (size < minimum || size > remaining || (size & 3) != 0)
            { throw new InvalidDataException("Invalid EMF record length."); }
        }

        private static int Int32(ReadOnlySpan<byte> data, int offset) =>
            BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
    }
}

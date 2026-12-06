// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs;
using Mediana.Codecs.Jpeg;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;

namespace Mediana.Images.Insta360
{
    /// <summary>Extends a JPEG registration to display the primary camera image in JPEG-based INSP files.
    /// Register this adapter in place of the supplied decoder. The camera image uses its stored projection.</summary>
    public class Insta360JpegImageDecoder(JpegImageDecoder jpeg) : ISynchronousImageDecoder, IImageInfoReader
    {
        private const int FooterLength = 78;
        private const int TrailerLengthOffset = 38;
        private static ReadOnlySpan<byte> TrailerMagic => "8db42d694ccc418790edff439fe026bf"u8;
        private readonly JpegImageDecoder _jpeg = jpeg ?? throw new ArgumentNullException(nameof(jpeg));

        public string ImplementationId => _jpeg.ImplementationId;
        public int ProbeLength => _jpeg.ProbeLength;
        public ImageDecoderFeatures Features => _jpeg.Features;

        public bool CanDecode(ReadOnlySpan<byte> prefix, long? encodedLength = null) => _jpeg.CanDecode(prefix, encodedLength);

        public ValueTask<ImageInfo> ReadInfoAsync(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryGetJpegRegion(encoded, out ReadOnlyMemory<byte> region))
            {
                return _jpeg.ReadInfoAsync(encoded, cancellationToken);
            }
            ImageInfo image = _jpeg.ReadEmbeddedInfo(region, out _, cancellationToken);
            return ValueTask.FromResult(new ImageInfo("insp", image.Width, image.Height, image.DimensionUnit, metadata: image.Metadata));
        }

        public ValueTask<VideoFrame> DecodeAsync(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Decode(encoded, request, allocator, cancellationToken));

        public VideoFrame Decode(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(allocator);
            request.Validate(Features);
            cancellationToken.ThrowIfCancellationRequested();
            if (TryGetJpegRegion(encoded, out ReadOnlyMemory<byte> region))
            {
                _jpeg.ReadEmbeddedInfo(region, out int length, cancellationToken);
                encoded = region[..length];
            }
            return _jpeg.Decode(encoded, request, allocator, cancellationToken);
        }

        private static bool TryGetJpegRegion(ReadOnlyMemory<byte> encoded, out ReadOnlyMemory<byte> region)
        {
            region = default;
            if (!encoded.Span.EndsWith(TrailerMagic)) { return false; }
            if (encoded.Length < FooterLength)
            {
                throw new InvalidDataException("The INSP trailer footer is truncated.");
            }
            ReadOnlySpan<byte> footer = encoded.Span[^FooterLength..];
            uint trailerLength = BinaryPrimitives.ReadUInt32LittleEndian(footer[TrailerLengthOffset..]);
            const int MinimumJpegLength = 4;
            if (trailerLength < FooterLength || trailerLength > encoded.Length - MinimumJpegLength)
            {
                throw new InvalidDataException("The INSP trailer length falls outside the file.");
            }
            region = encoded[..(encoded.Length - (int)trailerLength)];
            return true;
        }
    }
}

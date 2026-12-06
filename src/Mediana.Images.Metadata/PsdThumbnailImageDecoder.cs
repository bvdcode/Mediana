// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Jpeg;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;

namespace Mediana.Images.Metadata
{
    /// <summary>Decodes an embedded PSD or PSB thumbnail. Image information describes the document canvas.</summary>
    public class PsdThumbnailImageDecoder(JpegImageDecoder? jpegDecoder = null) : ISynchronousImageDecoder, IImageInfoReader
    {
        private static readonly PsdMetadataReader Metadata = new();
        private readonly JpegImageDecoder jpeg = jpegDecoder ?? new();

        public string ImplementationId => "psd.managed.thumbnail";
        public int ProbeLength => PsdResourceReader.SignatureLength;
        public ImageDecoderFeatures Features => ImageDecoderFeatures.SingleImage;
        public bool CanDecode(ReadOnlySpan<byte> prefix, long? encodedLength = null) => PsdResourceReader.CanRead(prefix);

        public ValueTask<ImageInfo> ReadInfoAsync(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken = default)
            => Metadata.ReadInfoAsync(encoded, cancellationToken);

        public ValueTask<VideoFrame> DecodeAsync(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Decode(encoded, request, allocator, cancellationToken));

        public VideoFrame Decode(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(allocator);
            request.Validate(Features);
            cancellationToken.ThrowIfCancellationRequested();
            PsdThumbnail thumbnail = SelectThumbnail(encoded, cancellationToken);
            ulong pixels = (ulong)thumbnail.Width * thumbnail.Height;
            if (request.MaximumPixels is int limit && pixels > (uint)limit)
            { throw new InvalidDataException("PSD thumbnail exceeds MaximumPixels."); }
            if (pixels > (uint)(Array.MaxLength / 4))
            { throw new NotSupportedException("PSD thumbnail exceeds the supported frame size."); }
            if (!thumbnail.IsJpeg)
            {
                VideoFormat format = new((int)thumbnail.Width, (int)thumbnail.Height, VideoPixelFormat.Rgba32,
                    VideoColorInfo.Srgb, SampleAspectRatio.Square);
                return CopyRgb(thumbnail.Pixels.Span, (int)thumbnail.Stride, 3, thumbnail.IsBgr, format, allocator, cancellationToken);
            }

            ImageDecodeRequest fullThumbnail = request with { PreferredWidth = null, PreferredHeight = null, PreferredLongEdge = null };
            using VideoFrame frame = jpeg.Decode(thumbnail.Pixels, fullThumbnail, allocator, cancellationToken);
            if (frame.Format.Width != thumbnail.Width || frame.Format.Height != thumbnail.Height)
            { throw new InvalidDataException("PSD thumbnail dimensions disagree with its JPEG."); }
            if (frame.Format.PixelFormat != VideoPixelFormat.Rgba32)
            { throw new NotSupportedException("PSD JPEG thumbnails require RGB samples."); }
            if (!thumbnail.IsBgr) { return frame.Retain(); }
            PlaneLayout plane = frame.Planes[0];
            return CopyRgb(frame.Data.Span[plane.Offset..], plane.Stride, 4, true, frame.Format, allocator, cancellationToken);
        }

        private static PsdThumbnail SelectThumbnail(ReadOnlyMemory<byte> encoded, CancellationToken token)
        {
            PsdResourceReader reader = new(encoded);
            PsdThumbnail? best = null;
            while (reader.HasResource)
            {
                token.ThrowIfCancellationRequested();
                (int id, _, ReadOnlyMemory<byte> payload) = reader.ReadResource();
                if (id is not (PsdResourceReader.LegacyThumbnail or PsdResourceReader.Thumbnail)) { continue; }
                PsdThumbnail candidate = PsdThumbnail.Read(payload, id);
                ulong area = (ulong)candidate.Width * candidate.Height;
                if (best is not PsdThumbnail previous || area > (ulong)previous.Width * previous.Height ||
                    (area == (ulong)previous.Width * previous.Height && previous.IsBgr && !candidate.IsBgr))
                { best = candidate; }
            }

            return best ?? throw new NotSupportedException("The Photoshop file contains no embedded thumbnail.");
        }

        private static VideoFrame CopyRgb(ReadOnlySpan<byte> source, int stride, int pixelSize, bool isBgr,
            VideoFormat format, MediaBufferAllocator allocator, CancellationToken token)
        {
            PlaneLayout[] planes = format.CreateTightLayout();
            int red = isBgr ? 2 : 0, blue = isBgr ? 0 : 2;
            using WritableMediaBuffer output = allocator.Allocate((int)planes[0].EndOffset);
            Span<byte> pixels = output.Span;
            for (int y = 0; y < format.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> row = source.Slice(y * stride, format.Width * pixelSize);
                Span<byte> destination = pixels.Slice(y * planes[0].Stride, planes[0].RowBytes);
                for (int x = 0, input = 0; x < destination.Length; x += 4, input += pixelSize)
                {
                    destination[x] = row[input + red];
                    destination[x + 1] = row[input + 1];
                    destination[x + 2] = row[input + blue];
                    destination[x + 3] = 255;
                }
            }
            token.ThrowIfCancellationRequested();
            using MediaBuffer buffer = output.Publish();
            return new(format, buffer, planes);
        }
    }
}

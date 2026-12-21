// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.IO;
using Mediana.Core.Metadata;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Drawing;

namespace Mediana.Images.Svg
{
    /// <summary>Registered SVG rasterization with bounded XML and rendering. No external resources are loaded implicitly.</summary>
    public class SvgImageDecoder(SvgReaderOptions? readerOptions = null, DrawingRenderOptions? renderOptions = null) : IImageDecoder, IImageInfoReader
    {
        public string ImplementationId => "svg.managed.image";
        public int ProbeLength => 512;
        public ImageDecoderFeatures Features => ImageDecoderFeatures.SingleImage;

        /// <summary>Recognizes XML byte signatures. Complete parsing validates the SVG root and encoding.</summary>
        public bool CanDecode(ReadOnlySpan<byte> prefix, long? encodedLength = null)
        {
            if (GZipInput.HasSignature(prefix))
            {
                Span<byte> header = stackalloc byte[512];
                int length = GZipInput.ReadPrefix(prefix, header);
                return IsXml(header[..length]);
            }
            return IsXml(prefix);
        }

        private static bool IsXml(ReadOnlySpan<byte> prefix)
        {
            if (prefix.StartsWith<byte>([0xef, 0xbb, 0xbf]))
            {
                prefix = prefix[3..];
            }
            if (prefix.StartsWith<byte>([0xff, 0xfe, 0, 0])) { return HasMarkup(prefix[4..], 4, 0); }
            if (prefix.StartsWith<byte>([0, 0, 0xfe, 0xff])) { return HasMarkup(prefix[4..], 4, 3); }
            if (prefix.StartsWith<byte>([0xff, 0xfe])) { return HasMarkup(prefix[2..], 2, 0); }
            if (prefix.StartsWith<byte>([0xfe, 0xff])) { return HasMarkup(prefix[2..], 2, 1); }
            return prefix.TrimStart(" \r\n\t"u8).StartsWith("<"u8)
                || prefix.StartsWith<byte>([0, 0, 0, 0x3c])
                || prefix.StartsWith<byte>([0, 0x3c, 0, 0x3f]);
        }

        private static bool HasMarkup(ReadOnlySpan<byte> prefix, int width, int lowByte)
        {
            while (prefix.Length >= width)
            {
                if (prefix[..lowByte].ContainsAnyExcept((byte)0) || prefix[(lowByte + 1)..width].ContainsAnyExcept((byte)0))
                {
                    return false;
                }
                byte value = prefix[lowByte];
                if (value == '<') { return true; }
                if (!" \r\n\t"u8.Contains(value)) { return false; }
                prefix = prefix[width..];
            }
            return false;
        }

        public ValueTask<ImageInfo> ReadInfoAsync(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(SvgReader.ReadInfo(encoded, readerOptions, cancellationToken));

        public async ValueTask<VideoFrame> DecodeAsync(ReadOnlyMemory<byte> encoded, ImageDecodeRequest request,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(allocator);
            request.Validate(Features);
            SvgReaderOptions configured = readerOptions ?? new();
            MediaBufferAllocator imageBudget = configured.ImageAllocator ?? allocator;
            if (!imageBudget.IsWithin(allocator))
            {
                throw new ArgumentException("The SVG image allocator must belong to the operation allocation budget.", nameof(readerOptions));
            }
            SvgReaderOptions options = configured with
            {
                Text = request.Resources is null ? configured.Text : await request.Resources.GetAsync<TextOptions>(cancellationToken).ConfigureAwait(false) ?? configured.Text,
                ImageAllocator = imageBudget,
                Images = request.Images ?? readerOptions?.Images ?? Imaging.ImageResources.DefaultDecoders,
                WarningHandler = readerOptions?.WarningHandler + request.WarningHandler
            };
            using SvgDocument document = await SvgReader.ReadAsync(encoded, options, cancellationToken).ConfigureAwait(false);
            using PixelBuffer pixels = SvgRenderer.Render(document, renderOptions, cancellationToken, allocator);
            return pixels.PublishVideoFrame(cancellationToken);
        }
    }
}

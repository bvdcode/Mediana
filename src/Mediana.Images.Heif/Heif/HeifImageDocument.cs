// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Images.Heif.Container
{
    internal class HeifImageDocument
    {
        private readonly HeifContainer container;
        private readonly IReadOnlyDictionary<uint, ImageProperties> metadata;
        private readonly HeicDecodeOptions options;

        internal HeifImageDocument(ReadOnlyMemory<byte> encoded, HeicDecodeOptions options, uint codedType, int? requestedPixels = null)
        {
            this.options = options;
            container = new HeifContainerReader(options).Read(encoded);
            int maxPixels = Math.Min(options.MaxPixels, requestedPixels ?? options.MaxPixels);
            Dictionary<uint, ImageProperties> images = [];
            foreach (HeifItem item in container.Items.Values)
            {
                if (item.Type == codedType || item.Type == HeifBox.Code("grid") || item.Type == HeifBox.Code("iden") ||
                    item.Type == HeifBox.Code("iovl"))
                {
                    ImageProperties properties = ImageProperties.Read(container, item);
                    if ((long)properties.Width * properties.Height > maxPixels)
                    {
                        throw new InvalidDataException("Image dimensions exceed the pixel limit.");
                    }
                    images.Add(item.Id, properties);
                }
            }
            metadata = images;
        }

        internal uint PrimaryItemId => container.PrimaryItemId;

        internal Task<RgbaImage> DecodeImageAsync(uint itemId, CancellationToken cancellationToken)
        {
            if (!container.Items.ContainsKey(itemId))
            {
                throw new ArgumentOutOfRangeException(nameof(itemId), "The document has no item with this identifier.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new ImageItemDecoder(container, metadata, options, cancellationToken).DecodeAsync(itemId);
        }

        internal async Task<VideoFrame> DecodePrimaryFrameAsync(SampleAspectRatio aspectRatio, MediaBufferAllocator allocator,
            CancellationToken cancellationToken, AvifImageItemDecoder? avif = null, Action<string>? warningHandler = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!metadata.TryGetValue(PrimaryItemId, out ImageProperties? properties))
            {
                if (avif is null) { throw new UnsupportedHeicFeatureException("primary image item type"); }
                throw new NotSupportedException("The AVIF primary image uses an unsupported item type.");
            }
            (int width, int height) = properties.GetDisplaySize(cancellationToken);
            using WritableMediaBuffer output = allocator.Allocate(checked(width * height * 4));
            ImageItemDecoder decoder = new(container, metadata, options, cancellationToken, avif);
            RgbaImage image = await decoder.DecodeToAsync(PrimaryItemId, output.Memory).ConfigureAwait(false);
            VideoFormat format = image.GetVideoFormat(aspectRatio);
            avif?.ReportWarnings(warningHandler);
            cancellationToken.ThrowIfCancellationRequested();
            using MediaBuffer buffer = output.Publish();
            return new VideoFrame(format, buffer, format.CreateTightLayout());
        }
    }
}

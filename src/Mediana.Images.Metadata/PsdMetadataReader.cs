// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;
using Mediana.Codecs;
using Mediana.Codecs.Jpeg;
using Mediana.Core.Metadata;
using Mediana.Formats.Metadata;

namespace Mediana.Images.Metadata
{
    public class PsdMetadataReader : ImageMetadataReader
    {
        private static readonly JpegImageDecoder Jpeg = new();
        public override string ImplementationId => "psd.managed.metadata";
        public override int ProbeLength => PsdResourceReader.SignatureLength;
        public override bool CanRead(ReadOnlySpan<byte> prefix, long? encodedLength = null) => PsdResourceReader.CanRead(prefix);

        public override ImageInspection Inspect(ReadOnlyMemory<byte> encoded, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PsdResourceReader reader = new(encoded);
            List<MediaProperty> properties = [new("psd", "version", reader.Version), new("psd", "channels", reader.Channels),
                new("psd", "bit_depth", reader.Depth), new("psd", "color_mode", reader.Mode),
                new("image", "source_width", reader.Width), new("image", "source_height", reader.Height)];
            List<MediaMetadata> children = [];
            List<EncodedImagePreview> previews = [];
            while (reader.HasResource)
            {
                cancellationToken.ThrowIfCancellationRequested();
                (int id, ReadOnlyMemory<byte> name, ReadOnlyMemory<byte> payload) = reader.ReadResource();
                List<MediaProperty> resource = [new("psd", "id", id), new("psd", "byte_length", (uint)payload.Length)];
                if (!name.IsEmpty) { resource.Add(new("psd", "pascal_name", MediaPropertyValue.FromBytes(name.Span))); }
                List<MediaMetadata> nested = [];
                switch (id)
                {
                    case 1058:
                    case 1059:
                        nested.Add(ExifMetadataReader.Read(payload, cancellationToken));
                        break;
                    case 1039:
                        resource.Add(new("icc", "profile", MediaPropertyValue.FromBytes(payload.Span)));
                        break;
                    case 1060:
                        resource.Add(new("xmp", "packet", Encoding.UTF8.GetString(payload.Span)));
                        break;
                    case PsdResourceReader.LegacyThumbnail:
                    case PsdResourceReader.Thumbnail:
                        InspectThumbnail(PsdThumbnail.Read(payload, id), resource, previews, cancellationToken);
                        break;
                }
                children.Add(new("resource/" + children.Count, resource, nested));
            }
            properties.Add(new("psd", "compression", reader.Compression));
            return new(new(reader.Version == 1 ? "psd" : "psb", reader.Width, reader.Height, ImageDimensionUnit.Pixels,
                metadata: ImageMetadataScopes.WithPreviews(properties, children, previews)), previews);
        }

        private static void InspectThumbnail(PsdThumbnail thumbnail, List<MediaProperty> metadata,
            List<EncodedImagePreview> previews, CancellationToken token)
        {
            string order = thumbnail.IsBgr ? "BGR" : "RGB";
            metadata.Add(new("psd", "thumbnail_format", thumbnail.IsJpeg ? 1U : 0U));
            metadata.Add(new("psd", "thumbnail_width", thumbnail.Width));
            metadata.Add(new("psd", "thumbnail_height", thumbnail.Height));
            metadata.Add(new("psd", "thumbnail_component_order", order));
            if (!thumbnail.IsJpeg) { return; }
            ImageInfo info = Jpeg.ReadInfo(thumbnail.Pixels, token);
            if (info.Width != thumbnail.Width || info.Height != thumbnail.Height)
            { throw new InvalidDataException("PSD thumbnail dimensions disagree with its JPEG."); }
            previews.Add(new(new("jpeg", thumbnail.Width, thumbnail.Height, ImageDimensionUnit.Pixels,
                metadata: new("preview", [new("psd", "component_order", order)], [info.Metadata])), thumbnail.Pixels));
        }
    }
}

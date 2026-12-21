// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Lagarith
{
    public class LagarithStreamMetadataReader : IPacketPrefixMetadataReader
    {
        public string ImplementationId => "mediana.lagarith.metadata";
        public string CodecId => LagarithConfiguration.CodecId;
        public int PacketProbeLength => 1;

        public StreamMetadata? Read(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            return null;
        }

        public StreamMetadata? ReadPacketPrefix(EncodedStreamInfo stream, ReadOnlySpan<byte> prefix)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Format != StreamFormats.Lagarith || prefix.IsEmpty) { return null; }
            LagarithConfiguration config = LagarithConfiguration.Read(stream.Configuration.Span);
            VideoPixelFormat pixels = LagarithPictureLayout.GetPixelFormat((LagarithFrameType)prefix[0], config);
            return BitmapVideoFormat.Describe(BitmapVideoFormat.Create(stream, config.Width, config.Height, pixels));
        }
    }
}

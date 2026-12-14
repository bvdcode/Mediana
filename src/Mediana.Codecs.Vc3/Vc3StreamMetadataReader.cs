// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Vc3
{
    /// <summary>Reads opening VC-3 compression ID, geometry and color declarations.</summary>
    public class Vc3StreamMetadataReader : IPacketPrefixMetadataReader
    {
        public string ImplementationId => "mediana.vc3.metadata";
        public string CodecId => Vc3CodingUnitHeader.CodecId;
        public int PacketProbeLength => Vc3CodingUnitHeader.RowIndexOffset;

        public StreamMetadata? Read(EncodedStreamInfo stream)
        {
            Require(stream);
            return null;
        }

        public StreamMetadata ReadPacketPrefix(EncodedStreamInfo stream, ReadOnlySpan<byte> prefix)
        {
            Require(stream);
            Vc3CodingUnitHeader header = Vc3CodingUnitHeader.Read(prefix);
            return new VideoStreamMetadata([new(header.Width, header.FrameHeight, header.Sampling, header.Precision,
                header.Precision, !header.IsInterlaced, header.AspectRatio, header.Color)
            {
                CodecProfile = new(header.Profile.Name),
                PixelFormat = Vc3PictureLayout.CreatePixelFormat(header, stream.Format == StreamFormats.Vc3WithAvidAlpha),
            }]);
        }

        private static void Require(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != Vc3CodingUnitHeader.CodecId)
            {
                throw new ArgumentException("The stream does not contain VC-3 video.", nameof(stream));
            }
            if (stream.Format != StreamFormats.Vc3WithAvidAlpha)
            {
                StreamFormats.Vc3.Require(stream.Format);
            }
        }
    }
}

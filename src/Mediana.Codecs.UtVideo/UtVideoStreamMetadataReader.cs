// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.UtVideo
{
    public class UtVideoStreamMetadataReader : IStreamMetadataReader
    {
        public string ImplementationId => "mediana.utvideo.metadata";
        public string CodecId => UtVideoConfiguration.CodecId;

        public StreamMetadata? Read(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Format != StreamFormats.UtVideo) { return null; }
            UtVideoConfiguration config = UtVideoConfiguration.Read(stream.Configuration.Span);
            return BitmapVideoFormat.Describe(BitmapVideoFormat.Create(stream, config.Width, config.Height, config.PixelFormat, config.Matrix));
        }
    }
}

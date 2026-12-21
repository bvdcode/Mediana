// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.HuffYuv
{
    public class HuffYuvStreamMetadataReader : IStreamMetadataReader
    {
        public string ImplementationId => "mediana.huffyuv.metadata";
        public string CodecId => HuffYuvConfiguration.CodecId;

        public StreamMetadata? Read(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Format != StreamFormats.HuffYuv) { return null; }
            return ReadInterleaved(stream);
        }

        internal static VideoStreamMetadata ReadInterleaved(EncodedStreamInfo stream)
        {
            HuffYuvConfiguration config = HuffYuvConfiguration.Read(stream.Configuration);
            return BitmapVideoFormat.Describe(BitmapVideoFormat.Create(stream, config.Width, config.Height, config.PixelFormat));
        }
    }
}

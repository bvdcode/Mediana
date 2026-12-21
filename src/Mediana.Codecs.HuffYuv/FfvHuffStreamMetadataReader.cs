// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.HuffYuv
{
    public class FfvHuffStreamMetadataReader : IStreamMetadataReader
    {
        public string ImplementationId => "mediana.ffvhuff.metadata";
        public string CodecId => FfvHuffConfiguration.CodecId;

        public StreamMetadata? Read(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Format != StreamFormats.FfvHuff) { return null; }
            if (!FfvHuffConfiguration.UsesPlanarConfiguration(stream.Configuration.Span))
            {
                return HuffYuvStreamMetadataReader.ReadInterleaved(stream);
            }
            FfvHuffConfiguration config = FfvHuffConfiguration.Read(stream.Configuration);
            return BitmapVideoFormat.Describe(BitmapVideoFormat.Create(stream, config.Width, config.Height, config.PixelFormat));
        }
    }
}

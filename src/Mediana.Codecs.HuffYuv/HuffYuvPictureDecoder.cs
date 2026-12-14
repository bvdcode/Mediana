// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Entropy;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.HuffYuv
{
    internal class HuffYuvPictureDecoder
    {
        private readonly HuffYuvConfiguration configuration;
        private readonly MediaBufferAllocator allocator;
        private readonly HuffYuvTables tables;
        private readonly VideoFormat format;
        private readonly PlaneLayout[] layout;
        private readonly int bufferBytes;

        internal HuffYuvPictureDecoder(EncodedStreamInfo stream, HuffYuvConfiguration configuration, MediaBufferAllocator allocator)
        {
            this.configuration = configuration;
            this.allocator = allocator;
            tables = HuffYuvTables.Read(configuration);
            VideoColorInfo? color = configuration.PixelFormat == VideoPixelFormat.Rgba32
                ? new(ColorPrimaries.Unspecified, TransferFunction.Unspecified, MatrixCoefficients.Rgb, ColorRange.Full,
                    ChromaLocation.Unspecified) : null;
            format = new(configuration.Width, configuration.Height, configuration.PixelFormat, color,
                stream.AspectRatioDescription?.Value, stream.ColorDescription);
            layout = format.CreateTightLayout();
            bufferBytes = checked(layout[^1].Offset + layout[^1].Stride * layout[^1].Height);
        }

        internal VideoFrame Decode(MediaPacket packet, CancellationToken token)
        {
            ReadOnlySpan<byte> bytes = packet.Data.Span;
            if (!HuffYuvRandomAccessInspector.IsCompleteWordPacket(bytes.Length))
            {
                throw new InvalidDataException("A HuffYUV packet requires full 32-bit words.");
            }
            long minimumCodes = (long)configuration.Width * configuration.Height * configuration.CodedBits / 8;
            if (minimumCodes - 4 > (long)(bytes.Length - 4) * 8)
            {
                throw new InvalidDataException("The HuffYUV packet has too few bits for the coded picture.");
            }
            WordSwappedBitReader reader = new(bytes);
            if (configuration.PictureTables)
            {
                tables.ReadPictureTables(ref reader);
            }
            uint seed = reader.Read(32);
            using WritableMediaBuffer pixels = allocator.Allocate(bufferBytes);
            if (configuration.CodedBits is 12 or 16)
            {
                HuffYuvYuvPicture.Decode(ref reader, seed, configuration, tables, pixels.Span, layout, token);
            }
            else
            {
                HuffYuvRgbPicture.Decode(ref reader, seed, configuration, tables, pixels.Span, layout[0].Stride, token);
            }
            using MediaBuffer buffer = pixels.Publish();
            return new(format, buffer, layout, packet.PresentationTime ?? packet.DecodeTime, packet.Duration);
        }
    }
}

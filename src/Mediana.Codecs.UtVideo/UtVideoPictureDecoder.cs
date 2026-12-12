// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Codecs.Entropy;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.UtVideo
{
    internal class UtVideoPictureDecoder
    {
        private readonly UtVideoConfiguration configuration;
        private readonly MediaBufferAllocator allocator;
        private readonly VideoFormat format;
        private readonly PlaneLayout[] planes;
        private readonly int bufferBytes;

        internal UtVideoPictureDecoder(EncodedStreamInfo stream, UtVideoConfiguration configuration, MediaBufferAllocator allocator)
        {
            this.configuration = configuration;
            this.allocator = allocator;
            ColorRange range = configuration.Matrix == MatrixCoefficients.Rgb ? ColorRange.Full : ColorRange.Unspecified;
            VideoColorInfo color = new(Matrix: configuration.Matrix, Range: range);
            format = new(configuration.Width, configuration.Height, configuration.PixelFormat, color,
                stream.AspectRatioDescription?.Value, stream.ColorDescription);
            planes = format.CreateTightLayout();
            bufferBytes = checked((int)planes[^1].EndOffset);
        }

        internal VideoFrame Decode(MediaPacket packet, CancellationToken cancellationToken)
        {
            ReadOnlySpan<byte> input = packet.Data.Span;
            Span<int> planeEnds = stackalloc int[planes.Length];
            UtVideoPrediction prediction = UtVideoFrameLayout.Read(input, configuration.Bands, planeEnds);
            Span<short> table = stackalloc short[ByteHuffmanTable.StorageLength];
            int predictorRows = configuration.FieldPrediction ? 2 : 1;
            int vSub = configuration.PixelFormat.VerticalSubsampling;
            using WritableMediaBuffer pixels = allocator.Allocate(bufferBytes);
            int start = 0;
            for (int plane = 0; plane < planes.Length; plane++)
            {
                PlaneLayout layout = planes[plane];
                Span<byte> samples = pixels.Span.Slice(layout.Offset, layout.RowBytes * layout.Height);
                int rowGroup = predictorRows * (plane == 0 ? vSub : 1);
                UtVideoPlaneDecoder.Decode(input[start..planeEnds[plane]], samples, layout, table,
                    configuration.Bands, rowGroup, predictorRows, prediction, cancellationToken);
                start = planeEnds[plane];
            }
            if (configuration.PixelFormat.ColorModel == PlanarColorModel.Gbr)
            {
                RestoreRgb(pixels.Span);
            }
            using MediaBuffer buffer = pixels.Publish();
            return new(format, buffer, planes, packet.PresentationTime ?? packet.DecodeTime, packet.Duration);
        }

        private void RestoreRgb(Span<byte> pixels)
        {
            int sampleCount = format.Width * format.Height;
            ReadOnlySpan<byte> green = pixels[..sampleCount];
            Span<byte> blue = pixels.Slice(planes[1].Offset, sampleCount);
            Span<byte> red = pixels.Slice(planes[2].Offset, sampleCount);
            int index = 0;
            if (Vector.IsHardwareAccelerated)
            {
                Vector<byte> center = new(128);
                int lanes = Vector<byte>.Count;
                for (; index <= sampleCount - lanes; index += lanes)
                {
                    Vector<byte> bias = new Vector<byte>(green[index..]) - center;
                    Vector<byte> b = new Vector<byte>(blue[index..]) + bias;
                    Vector<byte> r = new Vector<byte>(red[index..]) + bias;
                    b.CopyTo(blue[index..]);
                    r.CopyTo(red[index..]);
                }
            }
            for (; index < sampleCount; index++)
            {
                int bias = green[index] - 128;
                blue[index] = (byte)(blue[index] + bias);
                red[index] = (byte)(red[index] + bias);
            }
        }
    }
}

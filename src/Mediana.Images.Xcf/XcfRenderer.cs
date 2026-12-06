// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Drawing;

namespace Mediana.Images.Xcf
{
    internal static class XcfRenderer
    {
        private const int TileEdge = XcfTileGrid.TileEdge;
        private const int TilePixels = TileEdge * TileEdge;
        private static readonly float[] SrgbToLinear = BuildLinearTable();

        public static VideoFrame Render(XcfDocument document, MediaBufferAllocator allocator, CancellationToken token)
        {
            using PixelBuffer canvas = new(document.Width, document.Height, allocator);
            if (document.LayerCount == 0) { return canvas.PublishVideoFrame(token); }
            using WritableMediaBuffer scratch = allocator.Allocate(TilePixels * 5);
            for (int index = document.LayerCount - 1; index >= 0; index--)
            {
                token.ThrowIfCancellationRequested();
                XcfLayer layer = new(document, document.GetLayerOffset(index), token);
                if (!layer.Visible || layer.Opacity == 0) { continue; }
                Layer(document, layer, canvas, scratch.Span, token);
            }
            if (document.Profile.IsEmpty) { return canvas.PublishVideoFrame(token); }
            using VideoFrame frame = canvas.PublishVideoFrame(token);
            VideoColorInfo color = new(ColorPrimaries.Unspecified, TransferFunction.Unspecified, MatrixCoefficients.Rgb, ColorRange.Full);
            return frame.WithFormat(new(document.Width, document.Height, VideoPixelFormat.Rgba32, color,
                SampleAspectRatio.Square, new IccColorDescription(document.Profile, false)));
        }

        private static void Layer(XcfDocument document, XcfLayer layer, PixelBuffer canvas, Span<byte> scratch, CancellationToken token)
        {
            int left = (int)Math.Clamp(-(long)layer.X, 0, layer.Width);
            int top = (int)Math.Clamp(-(long)layer.Y, 0, layer.Height);
            int right = (int)Math.Clamp((long)canvas.Width - layer.X, 0, layer.Width);
            int bottom = (int)Math.Clamp((long)canvas.Height - layer.Y, 0, layer.Height);
            if (left >= right || top >= bottom) { return; }
            XcfTileGrid tiles = new(document, layer.Pixels, layer.Width, layer.Height, layer.Channels);
            XcfTileGrid masks = XcfTileGrid.ReadLayerMask(document, layer, token);
            Span<byte> canvasPixels = canvas.Pixels.Span;
            for (int ty = top / TileEdge; ty <= (bottom - 1) / TileEdge; ty++)
            {
                int tileY = ty * TileEdge;
                int tileHeight = Math.Min(TileEdge, layer.Height - tileY);
                for (int tx = left / TileEdge; tx <= (right - 1) / TileEdge; tx++)
                {
                    token.ThrowIfCancellationRequested();
                    int tileX = tx * TileEdge;
                    int tileWidth = Math.Min(TileEdge, layer.Width - tileX);
                    long tileIndex = (long)ty * tiles.Columns + tx;
                    int count = tileWidth * tileHeight;
                    ReadOnlySpan<byte> tile = tiles.ReadTile(tileIndex, count, layer.Channels, scratch[..(TilePixels * 4)]);
                    ReadOnlySpan<byte> mask = layer.Mask != 0 ? masks.ReadTile(tileIndex, count, 1, scratch[(TilePixels * 4)..]) : default;
                    int x = Math.Max(left, tileX);
                    int columns = Math.Min(right - tileX, tileWidth) - (x - tileX);
                    for (int y = Math.Max(top, tileY); y < Math.Min(bottom, tileY + tileHeight); y++)
                    {
                        int source = (y - tileY) * tileWidth + (x - tileX);
                        int destination = ((layer.Y + y) * canvas.Width + (layer.X + x)) * 4;
                        CompositeRow(document, layer, tile.Slice(source * layer.Channels, columns * layer.Channels),
                            mask.IsEmpty ? default : mask.Slice(source, columns), canvasPixels.Slice(destination, columns * 4));
                    }
                }
            }
        }

        private static void CompositeRow(XcfDocument document, XcfLayer layer, ReadOnlySpan<byte> source,
            ReadOnlySpan<byte> mask, Span<byte> destination)
        {
            int layout = layer.Channels;
            float opacity = layer.Opacity;
            for (int pixel = 0; pixel < destination.Length / 4; pixel++)
            {
                ReadOnlySpan<byte> sample = source[(pixel * layout)..];
                float alpha = (layer.HasAlpha ? sample[layout - 1] / 255f : 1) * opacity;
                if (!mask.IsEmpty) { alpha *= mask[pixel] / 255f; }
                if (alpha <= 0) { continue; }
                ReadOnlySpan<byte> color = sample;
                int channelStep = layer.Type is 2 or 3 ? 0 : 1;
                if (layer.Type >= 4)
                {
                    int offset = sample[0] * 3;
                    if (offset >= document.Palette.Length) { throw new InvalidDataException("XCF palette index is out of range."); }
                    color = document.Palette[offset..];
                }
                Span<byte> output = destination[(pixel * 4)..];
                float remainder = output[3] / 255f * (1 - alpha);
                if (remainder > 0 && layer.UsesLinearCompositing && !document.Profile.IsEmpty)
                { throw new NotSupportedException("XCF linear blending in an embedded ICC color space is not supported."); }
                float resultAlpha = alpha + remainder;
                for (int channel = 0; channel < 3; channel++)
                {
                    byte value = color[channel * channelStep];
                    if (remainder == 0)
                    {
                        output[channel] = document.LinearSamples ? EncodeSrgb(value / 255f) : value;
                    }
                    else if (layer.UsesLinearCompositing)
                    {
                        float linear = document.LinearSamples ? value / 255f : SrgbToLinear[value];
                        output[channel] = EncodeSrgb((linear * alpha + SrgbToLinear[output[channel]] * remainder) / resultAlpha);
                    }
                    else
                    {
                        float nonlinear = document.LinearSamples ? ToSrgb(value / 255f) * 255 : value;
                        output[channel] = (byte)Math.Clamp((int)MathF.Round((nonlinear * alpha + output[channel] * remainder) / resultAlpha), 0, 255);
                    }
                }
                output[3] = (byte)Math.Clamp((int)MathF.Round(resultAlpha * 255), 0, 255);
            }
        }

        private static float[] BuildLinearTable()
        {
            float[] samples = new float[256];
            for (int i = 0; i < samples.Length; i++)
            {
                float srgb = i / 255f;
                samples[i] = srgb <= 0.04045f ? srgb / 12.92f : MathF.Pow((srgb + 0.055f) / 1.055f, 2.4f);
            }
            return samples;
        }

        private static float ToSrgb(float linear) => linear <= 0.0031308f ? linear * 12.92f : 1.055f * MathF.Pow(linear, 1 / 2.4f) - 0.055f;
        private static byte EncodeSrgb(float linear) => (byte)Math.Clamp((int)MathF.Round(ToSrgb(linear) * 255), 0, 255);
    }
}

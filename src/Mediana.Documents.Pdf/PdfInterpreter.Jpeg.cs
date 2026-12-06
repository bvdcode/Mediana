// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Jpeg;
using Mediana.Core.Memory;
using Mediana.Drawing;
using Mediana.Formats.Color;

namespace Mediana.Documents.Pdf
{
    internal partial class PdfInterpreter
    {
        private PixelBuffer DecodeJpeg(PdfObject obj, ReadOnlyMemory<byte> data, int width, int height, int bits, PdfValue space, bool stencil, int reduction)
        {
            if (stencil || bits != 8)
            {
                throw new InvalidDataException("PDF DCTDecode requires eight-bit image components.");
            }
            int components = space.Name() switch
            {
                "DeviceGray" or "G" => 1,
                "DeviceRGB" or "RGB" => 3,
                "DeviceCMYK" or "CMYK" => 4,
                _ => throw new NotSupportedException("PDF JPEG requires DeviceGray, DeviceRGB or DeviceCMYK.")
            };
            PdfValue parameters = Get(obj.Value, "DecodeParms");
            if (parameters.Kind == PdfValueKind.Array) { parameters = Resolve(parameters.Items[^1]); }
            if (parameters.Kind is not (PdfValueKind.Null or PdfValueKind.Dictionary))
            {
                throw new InvalidDataException("PDF JPEG decoding parameters require a dictionary.");
            }
            PdfValue transform = Get(parameters, "ColorTransform");
            int configured = transform.Kind == PdfValueKind.Null ? (components == 3 ? 1 : 0) : transform.Integer();
            if (configured is not (0 or 1)) { throw new InvalidDataException("Invalid PDF JPEG ColorTransform."); }
            PdfValue decode = Get(obj.Value, "Decode"), mask = ColorKey(obj);
            double[] endpoints = SampleRanges(decode, components, "Decode");
            double[] ranges = SampleRanges(mask.Kind == PdfValueKind.Array ? mask : PdfValue.Null, components, "Mask");
            long available = storage.Budget.Options.MaximumImageBytes - _imageBytes;
            if (available <= 0) { throw new MediaMemoryLimitException(1, available); }
            MediaBufferAllocator workspace = _imageAllocator.CreateScope(available);
            bool allowTail = storage.Budget.Options.AllowTrailingJpegData;
            using JpegImage image = JpegDecoder.DecodeReducedComponents(data, workspace, reduction, allowTail, out int consumed, new()
            {
                ValidationMode = storage.Budget.Options.ValidationMode,
                MaximumEncodedBytes = storage.Budget.Options.MaximumInputBytes,
                MaximumPixels = checked(width * height),
                AllowTrailingZeroPadding = true
            }, token);
            if (image.EncodedWidth != width || image.EncodedHeight != height || image.ComponentCount != components)
            {
                throw new InvalidDataException("PDF JPEG dimensions or component count differ from the image dictionary.");
            }
            if (allowTail && consumed < data.Length)
            {
                ReadOnlySpan<byte> tail = data.Span[consumed..];
                _warnings.Add(tail.Length <= 2 && !tail.ContainsAnyExcept((byte)0) ? "Ignored zero padding after JPEG EOI."
                    : "Ignored bytes after JPEG EOI in a PDF image.");
            }
            foreach (string warning in image.Warnings)
            {
                _warnings.Add(warning);
            }
            JpegColorSpace color;
            if (components == 1) { color = JpegColorSpace.Rgb; }
            else if (components == 4)
            {
                color = image.AdobeColorTransform switch
                {
                    0 => JpegColorSpace.Cmyk,
                    2 => JpegColorSpace.Ycck,
                    null => configured == 0 ? JpegColorSpace.Cmyk : JpegColorSpace.Ycck,
                    _ => throw new InvalidDataException("Invalid PDF CMYK JPEG component transform.")
                };
            }
            else
            {
                color = (image.AdobeColorTransform ?? configured) switch
                {
                    0 => JpegColorSpace.Rgb,
                    1 => JpegColorSpace.YCbCr,
                    _ => throw new InvalidDataException("Invalid PDF JPEG Adobe transform.")
                };
            }
            PixelBuffer pixels = new(image.Width, image.Height, _imageAllocator);
            bool transferred = false;
            try
            {
                if (components == 4)
                {
                    image.WriteCmykTo(pixels.Pixels.Span, color, token);
                    RemapJpeg(pixels, components, endpoints, ranges, color == JpegColorSpace.Ycck);
                }
                else
                {
                    image.WriteRgbaTo(pixels.Pixels.Span, color, token);
                    RemapJpeg(pixels, components, endpoints, ranges);
                }
                transferred = true;
                return pixels;
            }
            finally { if (!transferred) { pixels.Dispose(); } }
        }

        private double[] SampleRanges(PdfValue value, int components, string name)
        {
            if (value.Kind == PdfValueKind.Null) { return []; }
            if (value.Kind != PdfValueKind.Array || value.Items.Length != components * 2)
            {
                throw new InvalidDataException("Invalid PDF JPEG " + name + " array.");
            }
            double[] ranges = new double[components * 2];
            for (int i = 0; i < ranges.Length; i++)
            {
                PdfValue item = Resolve(value.Items[i]);
                if (name == "Mask")
                {
                    int sample = item.Integer();
                    if (sample is < 0 or > 255) { throw new InvalidDataException("Invalid PDF JPEG color-key range."); }
                    ranges[i] = sample;
                }
                else { ranges[i] = item.Numeric(); }
            }
            return ranges;
        }

        private void RemapJpeg(PixelBuffer pixels, int components, double[] endpoints, double[] mask, bool inverted = false)
        {
            if (components != 4 && endpoints.Length == 0 && mask.Length == 0) { return; }
            Span<byte> rgba = pixels.Pixels.Span;
            for (int y = 0; y < pixels.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                for (int x = 0; x < pixels.Width; x++)
                {
                    Span<byte> pixel = rgba.Slice((y * pixels.Width + x) * 4, 4);
                    bool transparent = mask.Length != 0;
                    for (int c = 0; c < components; c++)
                    {
                        int sample = inverted ? 255 - pixel[c] : pixel[c];
                        if (transparent && (sample < mask[c * 2] || sample > mask[c * 2 + 1])) { transparent = false; }
                        pixel[c] = endpoints.Length == 0 ? (byte)sample
                            : Channel(endpoints[c * 2] + sample * (endpoints[c * 2 + 1] - endpoints[c * 2]) / 255);
                    }
                    if (components == 1) { pixel[1] = pixel[0]; pixel[2] = pixel[0]; }
                    if (components == 4) { (pixel[0], pixel[1], pixel[2]) = DeviceCmyk.ToRgb(pixel[0], pixel[1], pixel[2], pixel[3]); }
                    pixel[3] = transparent ? (byte)0 : (byte)255;
                }
            }
            token.ThrowIfCancellationRequested();
        }
    }
}

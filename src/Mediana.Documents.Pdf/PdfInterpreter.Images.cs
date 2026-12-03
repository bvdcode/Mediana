// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Jbig2;
using Mediana.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
namespace Mediana.Documents.Pdf
{
    internal partial class PdfInterpreter
    {
        private readonly HashSet<PdfObject> _activeImages = [];
        private PdfImage Image(PdfObject obj, string name, int depth)
        {
            int width = Get(obj.Value, "Width").Integer(), height = Get(obj.Value, "Height").Integer();
            if (width <= 0 || height <= 0 || (long)width * height > storage.Budget.Options.MaximumImagePixels) { throw new InvalidDataException("PDF image exceeds its pixel limit."); }
            PdfValue filters = Get(obj.Value, "Filter");
            PdfValue terminal = filters.Kind == PdfValueKind.Array ? Resolve(filters.Items[^1]) : filters;
            string codec = terminal.Kind == PdfValueKind.Null ? string.Empty : terminal.Name();
            (int decodeWidth, int decodeHeight) = codec is "DCTDecode" or "JPXDecode"
                ? ReducedImageTarget(obj, depth) : (int.MaxValue, int.MaxValue);
            int reduction = codec switch
            {
                "DCTDecode" => JpegReduction(width, height, decodeWidth, decodeHeight),
                "JPXDecode" => BitOperations.Log2((uint)Math.Max(1, Math.Min(width / decodeWidth, height / decodeHeight))),
                _ => 1
            };
            PdfValue soft = obj.Value.Get("SMask"), mask = obj.Value.Get("Mask");
            PdfValue maskReference = soft.Kind != PdfValueKind.Null ? soft
                : mask.Kind == PdfValueKind.Reference && Resolve(mask).Kind != PdfValueKind.Array ? mask : PdfValue.Null;
            (int targetWidth, int targetHeight) = samplesPerPoint is double scale && depth == 0 && maskReference.Kind != PdfValueKind.Null
                ? ImageTarget(scale) : (int.MaxValue, int.MaxValue);
            (PdfObject, int, int, int) key = (obj, reduction, targetWidth, targetHeight);
            if (Get(obj.Value, "ImageMask").Number == 0 && _decodedImages.TryGetValue(key, out PdfImage? existing)) { return existing; }
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            if (depth >= storage.Budget.Options.MaximumDepth || !_activeImages.Add(obj)) { throw new InvalidDataException("Cyclic or excessive PDF image mask."); }
            PixelBuffer? pending = null;
            try
            {
                if (codec != "JPXDecode") { ReserveImageBytes(((width - 1L) / reduction + 1) * ((height - 1L) / reduction + 1) * 4); }
                ReadOnlyMemory<byte> data = storage.Decode(obj, token, image: true);
                PdfValue colorSpace = Get(obj.Value, "ColorSpace");
                bool stencil = Get(obj.Value, "ImageMask").Number != 0;
                int bits = stencil ? 1 : Get(obj.Value, "BitsPerComponent").Kind == PdfValueKind.Null && codec == "JPXDecode" ? 8 : Get(obj.Value, "BitsPerComponent").Integer();
                PixelBuffer pixels;
                if (codec == "DCTDecode")
                {
                    pixels = DecodeJpeg(obj, data, width, height, bits, colorSpace, stencil, reduction);
                }
                else if (codec == "JPXDecode")
                {
                    pixels = DecodeJpeg2000(obj, data, width, height, colorSpace, stencil, reduction);
                }
                else
                {
                    bool inverted = codec == "JBIG2Decode";
                    if (inverted)
                    {
                        PdfValue parameters = Get(obj.Value, "DecodeParms");
                        if (parameters.Kind == PdfValueKind.Array) { parameters = Resolve(parameters.Items[^1]); }
                        PdfValue global = parameters.Get("JBIG2Globals");
                        ReadOnlyMemory<byte> globals = global.Kind == PdfValueKind.Null ? ReadOnlyMemory<byte>.Empty : storage.Decode(storage.Object(global, token), token);
                        Jbig2Document jbig = Jbig2Decoder.Decode(data, globals, new() { MaximumEncodedBytes = storage.Budget.Options.MaximumInputBytes, MaximumPixels = storage.Budget.Options.MaximumImagePixels, MaximumPages = 1, MaximumWorkingBytes = storage.Budget.Options.MaximumImageBytes, ExpectedWidth = width, ExpectedHeight = height }, token);
                        if (jbig.Pages.Count != 1) { throw new InvalidDataException("PDF JBIG2 image requires one page."); }
                        data = jbig.Pages[0].Data;
                        bits = 1;
                    }
                    if (bits is not (1 or 2 or 4 or 8 or 16)) { throw new NotSupportedException("Unsupported PDF image component depth."); }
                    pixels = Samples(data.Span, width, height, bits, colorSpace, Get(obj.Value, "Decode"), ColorKey(obj), stencil, inverted);
                }
                pending = pixels;
                if (maskReference.Kind != PdfValueKind.Null)
                {
                    PdfObject maskObject = storage.Object(maskReference, token);
                    PdfImage alpha = Image(maskObject, name + "/mask", depth + 1);
                    PdfValue matteValue = soft.Kind == PdfValueKind.Null ? PdfValue.Null : Get(maskObject.Value, "Matte");
                    double[] matte = matteValue.Kind == PdfValueKind.Null ? [] : colorSpace.Text switch
                    {
                        "DeviceGray" or "G" => Numbers(matteValue, 1),
                        "DeviceRGB" or "RGB" => Numbers(matteValue, 3),
                        _ => throw new NotSupportedException("Preblended PDF masks require DeviceGray or DeviceRGB.")
                    };
                    int maskedWidth = Math.Max(pixels.Width, Math.Min(alpha.Width, targetWidth));
                    int maskedHeight = Math.Max(pixels.Height, Math.Min(alpha.Height, targetHeight));
                    if (maskedWidth != pixels.Width || maskedHeight != pixels.Height)
                    {
                        long count = (long)maskedWidth * maskedHeight;
                        _imageBytes = checked(_imageBytes + 4 * (count - (long)pixels.Width * pixels.Height));
                        if (count > storage.Budget.Options.MaximumImagePixels || _imageBytes > storage.Budget.Options.MaximumImageBytes)
                        { throw new InvalidDataException("PDF masked image exceeds its allocation limits."); }
                        using PixelBuffer basePixels = pixels;
                        pixels = new(maskedWidth, maskedHeight, _imageAllocator);
                        pending = pixels;
                        ApplyImageMask(basePixels, pixels, alpha, soft.Kind != PdfValueKind.Null, matte);
                    }
                    else { ApplyImageMask(pixels, pixels, alpha, soft.Kind != PdfValueKind.Null, matte); }
                }
                PdfImage result = new(name, pixels);
                if (!stencil) { _decodedImages.Add(key, result); }
                _images.Add(result); pending = null; return result;
            }
            finally { pending?.Dispose(); _activeImages.Remove(obj); }
        }

        private void ReserveImageBytes(long bytes)
        {
            if (bytes > storage.Budget.Options.MaximumImageBytes - _imageBytes)
            { throw new InvalidDataException("PDF page images exceed their byte limit."); }
            _imageBytes += bytes;
        }

        private void ApplyImageMask(PixelBuffer image, PixelBuffer result, PdfImage alpha, bool soft, ReadOnlySpan<double> matte)
        {
            ReadOnlySpan<byte> imagePixels = image.Pixels.Span, maskPixels = alpha.Pixels.Span;
            Span<byte> output = result.Pixels.Span;
            bool imageSameWidth = image.Width == result.Width, maskSameWidth = alpha.Width == result.Width;
            for (int y = 0; y < result.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                int imageRow = SampleAt(y, image.Height, result.Height) * image.Width;
                int maskRow = SampleAt(y, alpha.Height, result.Height) * alpha.Width;
                for (int x = 0; x < result.Width; x++)
                {
                    int offset = (y * result.Width + x) * 4;
                    int source = (imageRow + (imageSameWidth ? x : SampleAt(x, image.Width, result.Width))) * 4;
                    int mask = (maskRow + (maskSameWidth ? x : SampleAt(x, alpha.Width, result.Width))) * 4;
                    byte opacity = maskPixels[mask + (soft ? 0 : 3)];
                    imagePixels.Slice(source, 3).CopyTo(output[offset..]);
                    if (!matte.IsEmpty && opacity is > 0 and < 255)
                    {
                        for (int c = 0; c < 3; c++)
                        {
                            double background = matte[matte.Length == 1 ? 0 : c];
                            output[offset + c] = Channel(background + (imagePixels[source + c] - 255 * background) / opacity);
                        }
                    }
                    output[offset + 3] = (byte)((imagePixels[source + 3] * opacity + 127) / 255);
                }
            }

            static int SampleAt(int pixel, int count, int outputCount) => (int)(((2L * pixel + 1) * count) / (2L * outputCount));
        }

        private PdfValue ColorKey(PdfObject obj)
        {
            if (obj.Value.Get("SMask").Kind != PdfValueKind.Null) { return PdfValue.Null; }
            PdfValue declaration = obj.Value.Get("Mask");
            PdfValue mask = Resolve(declaration);
            return mask.Kind switch
            {
                PdfValueKind.Null or PdfValueKind.Array => mask,
                PdfValueKind.Dictionary when declaration.Kind == PdfValueKind.Reference => PdfValue.Null,
                _ => throw new InvalidDataException("A PDF image Mask requires a sample range array or an image stream reference.")
            };
        }

        private PixelBuffer Samples(ReadOnlySpan<byte> samples, int width, int height, int bits, PdfValue space, PdfValue decode, PdfValue mask, bool stencil, bool inverted)
        {
            bool indexed = space.Kind == PdfValueKind.Array && Resolve(space.Items[0]).Text == "Indexed";
            PdfValue paletteSpace = space;
            ReadOnlyMemory<byte> palette = ReadOnlyMemory<byte>.Empty;
            int highest = 0;
            if (indexed)
            {
                if (space.Items.Length != 4) { throw new InvalidDataException("Invalid PDF indexed color space."); }
                paletteSpace = Resolve(space.Items[1]); highest = Resolve(space.Items[2]).Integer();
                PdfValue lookup = space.Items[3];
                palette = lookup.Kind == PdfValueKind.Reference ? storage.Decode(storage.Object(lookup, token), token) : Resolve(lookup).Bytes;
                if (highest is < 0 or > 255) { throw new InvalidDataException("Invalid PDF palette size."); }
            }
            int components = stencil ? 1 : PdfImageSamples.DeviceComponents(paletteSpace.Name());
            if (indexed && palette.Length < (highest + 1) * components) { throw new InvalidDataException("Truncated PDF palette."); }
            int channels = indexed || stencil ? 1 : components;
            int row = PdfImageSamples.RowBytes(width, channels, bits);
            if ((long)row * height != samples.Length) { throw new InvalidDataException("PDF image sample length mismatch."); }
            if (decode.Kind != PdfValueKind.Null && decode.Items.Length != channels * 2) { throw new InvalidDataException("Invalid PDF image Decode array."); }
            if (mask.Kind == PdfValueKind.Array && mask.Items.Length != channels * 2) { throw new InvalidDataException("Invalid PDF color-key mask."); }
            int maximum = (1 << bits) - 1;
            PixelBuffer output = new(width, height, _imageAllocator);
            bool completed = false;
            try
            {
                Span<double> values = stackalloc double[4];
                if (bits == 1 && channels == 1)
                {
                    Span<Rgba32> colors = stackalloc Rgba32[2];
                    for (int sample = 0; sample < colors.Length; sample++)
                    {
                        values[0] = DecodeSample(sample, 0);
                        Rgba32 result = SampleColor(values, components, palette.Span, highest, stencil);
                        colors[inverted ? 1 - sample : sample] = IsMasked(sample, 0) ? result with { A = 0 } : result;
                    }
                    ExpandBilevel(samples, output, row, colors, token);
                    completed = true;
                    return output;
                }
                for (int y = 0; y < height; y++)
                {
                    token.ThrowIfCancellationRequested();
                    for (int x = 0; x < width; x++)
                    {
                        bool transparent = mask.Kind == PdfValueKind.Array;
                        for (int c = 0; c < channels; c++)
                        {
                            int bit = (x * channels + c) * bits, sample = 0;
                            for (int k = 0; k < bits; k++) { int index = bit + k; sample = (sample << 1) | ((samples[y * row + index / 8] >> (7 - index % 8)) & 1); }
                            if (inverted) { sample ^= maximum; }
                            transparent = transparent && IsMasked(sample, c);
                            values[c] = DecodeSample(sample, c);
                        }
                        Rgba32 result = SampleColor(values, components, palette.Span, highest, stencil);
                        output[x, y] = transparent ? result with { A = 0 } : result;
                    }
                }
                completed = true;
                return output;
            }
            finally { if (!completed) { output.Dispose(); } }

            bool IsMasked(int sample, int channel) => mask.Kind == PdfValueKind.Array &&
                sample >= mask.Items[channel * 2].Numeric() && sample <= mask.Items[channel * 2 + 1].Numeric();

            double DecodeSample(int sample, int channel)
            {
                double low = decode.Kind == PdfValueKind.Null ? 0 : decode.Items[channel * 2].Numeric();
                double high = decode.Kind == PdfValueKind.Null ? indexed ? maximum : 1 : decode.Items[channel * 2 + 1].Numeric();
                return low + sample * (high - low) / maximum;
            }
        }

        private Rgba32 SampleColor(Span<double> values, int components, ReadOnlySpan<byte> palette, int highest, bool stencil)
        {
            if (stencil) { return _state.Fill with { A = Channel(1 - values[0]) }; }
            if (!palette.IsEmpty)
            {
                int index = Math.Clamp((int)Math.Round(values[0]), 0, highest);
                for (int c = 0; c < components; c++) { values[c] = palette[index * components + c] / 255.0; }
            }
            return components switch
            {
                1 => new(Channel(values[0]), Channel(values[0]), Channel(values[0])),
                3 => new(Channel(values[0]), Channel(values[1]), Channel(values[2])),
                4 => new(Channel(1 - Math.Min(1, values[0] + values[3])), Channel(1 - Math.Min(1, values[1] + values[3])), Channel(1 - Math.Min(1, values[2] + values[3]))),
                _ => throw new InvalidDataException("Invalid PDF component count.")
            };
        }

        private static void ExpandBilevel(ReadOnlySpan<byte> samples, PixelBuffer output, int stride,
            ReadOnlySpan<Rgba32> colors, CancellationToken token)
        {
            Span<Rgba32> pixels = MemoryMarshal.Cast<byte, Rgba32>(output.Pixels.Span);
            for (int y = 0; y < output.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> source = samples.Slice(y * stride, stride);
                Span<Rgba32> row = pixels.Slice(y * output.Width, output.Width);
                for (int x = 0; x < row.Length; x++)
                {
                    row[x] = colors[(source[x >> 3] >> (7 - (x & 7))) & 1];
                }
            }
        }
    }
}

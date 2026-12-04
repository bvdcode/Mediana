// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Jpeg;

namespace Mediana.Documents.Pdf
{
    internal static class PdfInlineImage
    {
        internal static PdfObject? Read(PdfSyntax syntax, PdfStorage storage, PdfValue resources, bool retain, CancellationToken token,
            bool accountDecoded = true)
        {
            Dictionary<string, PdfValue> fields = Dictionary(syntax);
            PdfValue dictionary = new(PdfValueKind.Dictionary) { Entries = fields };
            PdfReaderOptions options = storage.Budget.Options;
            int width = dictionary.Get("Width").Integer(), height = dictionary.Get("Height").Integer();
            long pixels = (long)width * height;
            if (width <= 0 || height <= 0 || pixels > options.MaximumImagePixels)
            { throw new InvalidDataException("PDF inline image exceeds its pixel limit."); }

            PdfValue im = dictionary.Get("ImageMask");
            if (im.Kind is not (PdfValueKind.Null or PdfValueKind.Boolean))
            { throw new InvalidDataException("PDF inline ImageMask requires a boolean."); }
            bool stencil = im.Number != 0;
            PdfValue bpc = dictionary.Get("BitsPerComponent");
            int bits = stencil ? 1 : bpc.Integer();
            if (bits is not (1 or 2 or 4 or 8 or 16) || stencil && bpc.Kind != PdfValueKind.Null && bpc.Integer() != 1)
            { throw new InvalidDataException("Invalid PDF inline image component depth."); }
            if (!stencil)
            {
                fields["ColorSpace"] = Color(dictionary.Get("ColorSpace"), storage, resources, token);
            }

            ReadOnlyMemory<byte> source = syntax.Data[syntax.Position..];
            if (source.IsEmpty || !PdfSyntax.White(source.Span[0])) { throw new InvalidDataException("PDF inline image ID requires a whitespace separator."); }
            int start = syntax.Position + 1;
            source = syntax.Data[start..];
            PdfValue[] filters = NormalizeFilters(dictionary.Get("Filter"));
            PdfValue parameters = dictionary.Get("DecodeParms");
            ValidateParameters(parameters, filters.Length);
            ReadOnlyMemory<byte> payload = default;
            int length;
            if (filters.Length == 0)
            {
                PdfValue space = dictionary.Get("ColorSpace");
                int components = stencil || space.Kind == PdfValueKind.Array ? 1 : PdfImageSamples.DeviceComponents(space.Name());
                long bytes = (long)PdfImageSamples.RowBytes(width, components, bits) * height;
                if (bytes > source.Length || bytes > options.MaximumDecodedBytes)
                { throw new InvalidDataException("PDF inline image samples exceed the available bytes."); }
                length = (int)bytes;
                payload = source[..length];
            }
            else
            {
                string outer = filters[0].Name();
                PdfValue outerParameters = parameters.Kind == PdfValueKind.Array ? parameters.Items[0] : parameters;
                if (outer == "DCTDecode")
                {
                    length = JpegDecoder.MeasureEmbeddedComponents(source, (int)pixels, token);
                    payload = source[..length];
                    fields["Filter"] = FilterValue(filters);
                }
                else if (outer == "CCITTFaxDecode")
                {
                    if (bits != 1 || filters.Length != 1)
                    { throw new InvalidDataException("Inline CCITT requires one-bit samples and a terminal filter."); }
                    payload = PdfCcittImage.Decode(source, dictionary, outerParameters, storage, retain, out length, out int decoded, token);
                    fields["Filter"] = PdfValue.Null;
                    fields["DecodeParms"] = PdfValue.Null;
                    if (!retain && accountDecoded) { storage.Budget.Decoded(decoded); }
                }
                else if (retain)
                {
                    payload = PdfFilters.Decode(source, outer, outerParameters, options.MaximumDecodedBytes, out length, token);
                    fields["Filter"] = FilterValue(filters[1..]);
                    fields["DecodeParms"] = parameters.Kind == PdfValueKind.Array ? FilterValue(parameters.Items[1..]) : PdfValue.Null;
                    if (filters.Length > 1) { storage.Budget.Decoded(payload.Length); }
                }
                else
                {
                    length = PdfFilters.Measure(source.Span, outer, outerParameters, options.MaximumDecodedBytes, out int decoded, token);
                    if (accountDecoded) { storage.Budget.Decoded(decoded); }
                }
            }

            syntax.Position = start + length;
            if (syntax.Position >= syntax.Data.Length || !PdfSyntax.White(syntax.Data.Span[syntax.Position]))
            { throw new InvalidDataException("PDF inline image data must be followed by a whitespace separator and EI."); }
            syntax.Expect("EI");
            return retain ? new(dictionary, payload, HasStream: true) : null;
        }

        private static Dictionary<string, PdfValue> Dictionary(PdfSyntax syntax)
        {
            Dictionary<string, PdfValue> entries = new(StringComparer.Ordinal);
            while (true)
            {
                PdfValue key = syntax.Read();
                if (key.Kind == PdfValueKind.Keyword && key.Text == "ID") { return entries; }
                string name = key.Name() switch
                {
                    "BPC" => "BitsPerComponent",
                    "CS" => "ColorSpace",
                    "D" => "Decode",
                    "DP" => "DecodeParms",
                    "F" => "Filter",
                    "H" => "Height",
                    "IM" => "ImageMask",
                    "I" => "Interpolate",
                    "W" => "Width",
                    var value => value
                };
                PdfValue entry = syntax.Read();
                if (entry.Kind is PdfValueKind.Keyword or PdfValueKind.Reference || !entries.TryAdd(name, entry))
                { throw new InvalidDataException("Invalid PDF inline image dictionary entry: " + name); }
            }
        }

        private static PdfValue Color(PdfValue space, PdfStorage storage, PdfValue resources, CancellationToken token)
        {
            if (space.Kind == PdfValueKind.Name)
            {
                string name = space.Text;
                string device = DeviceName(name);
                if (device is "DeviceGray" or "DeviceRGB" or "DeviceCMYK") { return new(PdfValueKind.Name) { Text = device }; }
                PdfValue declared = storage.Resolve(resources.Get("ColorSpace"), token);
                space = storage.Resolve(declared.Get(name), token);
            }
            if (space.Kind == PdfValueKind.Name && space.Text is "DeviceGray" or "DeviceRGB" or "DeviceCMYK") { return space; }
            if (space.Kind == PdfValueKind.Array && space.Items.Length == 4 && space.Items[0].Name() is "Indexed" or "I")
            {
                PdfValue baseSpace = storage.Resolve(space.Items[1], token);
                string name = DeviceName(baseSpace.Name());
                _ = PdfImageSamples.DeviceComponents(name);
                return new(PdfValueKind.Array)
                {
                    Items = [new(PdfValueKind.Name) { Text = "Indexed" }, new(PdfValueKind.Name) { Text = name }, space.Items[2], space.Items[3]]
                };
            }
            throw new NotSupportedException("Unsupported PDF inline image color space.");
        }

        private static string DeviceName(string name) => name switch
        {
            "G" => "DeviceGray",
            "RGB" => "DeviceRGB",
            "CMYK" => "DeviceCMYK",
            _ => name
        };

        private static PdfValue[] NormalizeFilters(PdfValue value)
        {
            if (value.Kind == PdfValueKind.Null) { return []; }
            PdfValue[] filters = value.Kind == PdfValueKind.Array ? value.Items : [value];
            if (filters.Length == 0) { throw new InvalidDataException("Empty PDF inline image filter array."); }
            PdfValue[] normalized = new PdfValue[filters.Length];
            for (int i = 0; i < filters.Length; i++)
            {
                string name = filters[i].Name() switch
                {
                    "AHx" => "ASCIIHexDecode",
                    "A85" => "ASCII85Decode",
                    "Fl" => "FlateDecode",
                    "RL" => "RunLengthDecode",
                    "DCT" => "DCTDecode",
                    "CCF" => "CCITTFaxDecode",
                    "LZW" => "LZWDecode",
                    var filter => filter
                };
                if (name is "JPXDecode" or "JBIG2Decode") { throw new InvalidDataException("This PDF filter is forbidden for inline images: " + name); }
                if (name is "DCTDecode" or "CCITTFaxDecode" && i != filters.Length - 1)
                { throw new InvalidDataException("A JPEG or CCITT filter must end the inline image filter chain."); }
                normalized[i] = new(PdfValueKind.Name) { Text = name };
            }
            return normalized;
        }

        private static void ValidateParameters(PdfValue parameters, int count)
        {
            if (parameters.Kind == PdfValueKind.Null) { return; }
            if (parameters.Kind == PdfValueKind.Dictionary && count == 1) { return; }
            if (parameters.Kind == PdfValueKind.Array && parameters.Items.Length == count
                && parameters.Items.All(item => item.Kind is PdfValueKind.Null or PdfValueKind.Dictionary)) { return; }
            throw new InvalidDataException("PDF inline decode parameters do not match the filter chain.");
        }

        private static PdfValue FilterValue(PdfValue[] items) => items.Length == 0 ? PdfValue.Null : new(PdfValueKind.Array) { Items = items };
    }
}

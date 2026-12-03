// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OpenXml;
using System.Globalization;
using System.Xml.Linq;

namespace Mediana.Documents.Word
{
    internal partial class WordContentReader
    {
        private static readonly XNamespace Vml = "urn:schemas-microsoft-com:vml";
        private static readonly XNamespace Office = "urn:schemas-microsoft-com:office:office";

        private void ReadVmlPictures(XElement pict, string part, WordRunFormat format, List<WordInline> items)
        {
            foreach (XElement shape in pict.Elements())
            {
                if (shape.Name == Vml + "shapetype" || shape.Name == W + "binData") { continue; }
                if (shape.Name.Namespace != Vml || shape.Name.LocalName is not ("shape" or "rect" or "image"))
                { throw new NotSupportedException("Unsupported Word VML picture element: " + shape.Name.LocalName); }
                XElement data = shape.Name == Vml + "image" ? shape : shape.Element(Vml + "imagedata")
                    ?? throw new NotSupportedException("Word VML shapes require an image data element.");
                string id = (string?)data.Attribute(context.R + "id") ?? (string?)data.Attribute(Office + "relid")
                    ?? throw new NotSupportedException("Word VML pictures require an embedded image relationship.");

                Dictionary<string, string> style = ReadVmlStyle((string?)shape.Attribute("style"));
                double width = WordFormatReader.Positive(VmlLength(style, "width")), height = WordFormatReader.Positive(VmlLength(style, "height"));
                OpenXmlRelativeRectangle crop = new(VmlCrop(data, "cropleft"), VmlCrop(data, "croptop"),
                    VmlCrop(data, "cropright"), VmlCrop(data, "cropbottom"));
                if (!(crop.Width > 0 && crop.Height > 0) || !double.IsFinite(crop.Width) || !double.IsFinite(crop.Height))
                { throw new InvalidDataException("Invalid Word VML image crop."); }
                if (style.ContainsKey("flip") || style.TryGetValue("rotation", out string? rotation) && FiniteVmlNumber(rotation) != 0)
                { throw new NotSupportedException("Rotated or reflected Word VML pictures are not supported."); }
                WordPicture picture = LinkedPicture(part, id, width, height, format, crop);
                items.Add(VmlPlacement(shape, style, picture));
            }
        }

        private WordInline VmlPlacement(XElement shape, Dictionary<string, string> style, WordPicture picture)
        {
            string position = style.GetValueOrDefault("position", "static");
            if (position is "static" or "relative" && !style.ContainsKey("left") && !style.ContainsKey("top")) { return picture; }
            if (position != "absolute") { throw new NotSupportedException("Unsupported Word VML picture position: " + position); }
            XNamespace wordVml = "urn:schemas-microsoft-com:office:word";
            string? wrap = (string?)shape.Element(wordVml + "wrap")?.Attribute("type");
            if (wrap is not (null or "none") || style.GetValueOrDefault("mso-position-horizontal", "absolute") != "absolute"
                || style.GetValueOrDefault("mso-position-vertical", "absolute") != "absolute")
            { throw new NotSupportedException("Unsupported Word VML wrapping or alignment."); }
            string horizontal = style.GetValueOrDefault("mso-position-horizontal-relative", "text") switch
            {
                "text" => "column",
                "page" => "page",
                "margin" => "margin",
                _ => throw new NotSupportedException("Unsupported Word VML horizontal origin.")
            };
            string vertical = style.GetValueOrDefault("mso-position-vertical-relative", "text") switch
            {
                "text" => "paragraph",
                "page" => "page",
                "margin" => "margin",
                _ => throw new NotSupportedException("Unsupported Word VML vertical origin.")
            };
            int zIndex = int.Parse(style.GetValueOrDefault("z-index", "0"), CultureInfo.InvariantCulture);
            uint order = (uint)((long)zIndex - int.MinValue);
            return new WordAnchoredDrawing(picture, horizontal, vertical,
                VmlLength(style, "left") + VmlLength(style, "margin-left"), VmlLength(style, "top") + VmlLength(style, "margin-top"),
                picture.Height, zIndex < 0, order, null);
        }

        private WordPicture LinkedPicture(string part, string id, double width, double height, WordRunFormat format, OpenXmlRelativeRectangle crop)
        {
            string name = context.RelationshipPart(part, id);
            return new(name, context.Image(name), width, height, format, crop);
        }

        private static Dictionary<string, string> ReadVmlStyle(string? text)
        {
            Dictionary<string, string> properties = new(StringComparer.OrdinalIgnoreCase);
            foreach (string declaration in (text ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int colon = declaration.IndexOf(':');
                if (colon <= 0 || colon == declaration.Length - 1) { throw new InvalidDataException("Invalid Word VML style declaration."); }
                properties[declaration[..colon].Trim()] = declaration[(colon + 1)..].Trim().ToLowerInvariant();
            }
            return properties;
        }

        private static double VmlLength(Dictionary<string, string> style, string key)
        {
            if (!style.TryGetValue(key, out string? value)) { return 0; }
            if (value.EndsWith("px", StringComparison.Ordinal)) { return FiniteVmlNumber(value.AsSpan(0, value.Length - 2)) * 0.75; }
            if (value.Length > 0 && !char.IsAsciiLetter(value[^1])) { return FiniteVmlNumber(value) * 0.75; }
            return OpenXmlMeasurement.ToPoints(value, OpenXmlNumericUnit.Twip);
        }

        private static double VmlCrop(XElement image, string key)
        {
            string? value = (string?)image.Attribute(key);
            if (value is null) { return 0; }
            ReadOnlySpan<char> number = value.AsSpan().Trim();
            if (number.EndsWith("f")) { return FiniteVmlNumber(number[..^1]) / 65536; }
            if (number.EndsWith("%")) { return FiniteVmlNumber(number[..^1]) / 100; }
            return FiniteVmlNumber(number);
        }

        private static double FiniteVmlNumber(ReadOnlySpan<char> value) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number)
                ? number : throw new InvalidDataException("Invalid Word VML measurement.");
    }
}

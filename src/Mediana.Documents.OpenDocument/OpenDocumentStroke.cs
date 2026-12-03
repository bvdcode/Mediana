// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;
using System.Globalization;
using System.Xml.Linq;
using static Mediana.Documents.OpenDocument.OpenDocumentXml;
using static Mediana.Documents.OpenDocument.OpenDocumentTransforms;

namespace Mediana.Documents.OpenDocument
{
    internal static class OpenDocumentStroke
    {
        internal static StrokeStyle Read(OpenDocumentStyles styles, string family, string? name, string? mode)
        {
            string? Line(XName property) => styles.Property(family, name, Style + "graphic-properties", property);
            float width = F(Line(Svg + "stroke-width") is string size ? Points(size) : 0);
            StrokeCap cap = Line(Svg + "stroke-linecap") switch
            {
                null or "butt" => StrokeCap.Butt,
                "round" => StrokeCap.Round,
                "square" => StrokeCap.Square,
                _ => throw new NotSupportedException("Unsupported OpenDocument line cap.")
            };
            StrokeJoin join = Line(Draw + "stroke-linejoin") switch
            {
                null or "miter" or "middle" => StrokeJoin.Miter,
                "round" => StrokeJoin.Round,
                "bevel" => StrokeJoin.Bevel,
                _ => throw new NotSupportedException("Unsupported OpenDocument line join.")
            };
            IReadOnlyList<float> dashes = [];
            if (mode == "dash")
            {
                string dash = Line(Draw + "stroke-dash") ?? throw new InvalidDataException("Missing OpenDocument dash style name.");
                dashes = Pattern(styles.Dash(dash), width);
            }
            return new() { Width = width, Cap = cap, Join = join, Dashes = dashes };
        }

        private static IReadOnlyList<float> Pattern(XElement dash, float width)
        {
            List<float> values = [];
            float distance = Measure("distance", width);
            Add("dots1", "dots1-length");
            Add("dots2", "dots2-length");
            return values.AsReadOnly();

            void Add(string count, string length)
            {
                if ((string?)dash.Attribute(Draw + count) is not string value) { return; }
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int repeat) || repeat > 1000)
                { throw new InvalidDataException("Invalid OpenDocument dash repeat count."); }
                float size = Measure(length, width);
                for (int index = 0; index < repeat; index++) { values.Add(size); values.Add(distance); }
            }

            float Measure(string attribute, float standard) => (string?)dash.Attribute(Draw + attribute) switch
            {
                null => standard,
                string value when value.EndsWith('%') => F(standard * Number(value[..^1]) / 100),
                string value => F(Points(value))
            };
        }
    }
}

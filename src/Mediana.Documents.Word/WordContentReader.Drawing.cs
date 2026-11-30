// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OpenXml;
using Mediana.Drawing;
using System.Globalization;
using System.Xml.Linq;

namespace Mediana.Documents.Word
{
    internal partial class WordContentReader
    {
        private static readonly XNamespace WordShapeNamespace = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
        private XElement? _drawingTheme;
        private int _shapeDepth;

        private WordInline Drawing(XElement drawing, string part, WordRunFormat format)
        {
            XElement placement = drawing.Elements().SingleOrDefault(x => x.Name.LocalName is "inline" or "anchor")
                ?? throw new InvalidDataException("Word drawing placement is missing.");
            XNamespace wp = placement.Name.Namespace;
            XElement extent = placement.Element(wp + "extent") ?? throw new InvalidDataException("Word drawing size is missing.");
            double width = WordFormatReader.Positive(Emu(extent, "cx")), height = WordFormatReader.Positive(Emu(extent, "cy"));
            XElement? shape = placement.Descendants(WordShapeNamespace + "wsp").SingleOrDefault();
            WordInline content = shape is not null ? Shape(shape, part, width, height, format) : Picture(placement, part, format, width, height);
            if (placement.Name.LocalName == "inline")
            {
                if (content is WordShape) { throw new NotSupportedException("Inline Word shapes are not supported."); }
                return content;
            }
            if ((string?)placement.Attribute("simplePos") is not (null or "0" or "false"))
            { throw new NotSupportedException("Simple positioning of Word drawing anchors is not supported."); }
            XElement? wrap = placement.Elements().FirstOrDefault(item => item.Name.LocalName.StartsWith("wrap", StringComparison.Ordinal));
            double? wrapBottom = wrap?.Name.LocalName switch
            {
                "wrapNone" => null,
                "wrapTopAndBottom" when drawing.Ancestors(W + "hdr").Any() => Emu(placement, "distB"),
                _ => throw new NotSupportedException("Unsupported Word drawing wrap: " + wrap?.Name.LocalName)
            };
            (string horizontal, double x) = Position("positionH");
            (string vertical, double y) = Position("positionV");
            if (horizontal is not ("page" or "margin" or "column") || vertical is not ("page" or "margin" or "paragraph"))
            { throw new NotSupportedException("Unsupported Word drawing anchor origin."); }
            bool behind = (string?)placement.Attribute("behindDoc") is "1" or "true";
            uint order = uint.Parse((string?)placement.Attribute("relativeHeight") ?? "0", CultureInfo.InvariantCulture);
            return new WordAnchoredDrawing(content, horizontal, vertical, x, y, height, behind, order, wrapBottom);

            (string Origin, double Offset) Position(string name)
            {
                XElement position = placement.Element(wp + name) ?? throw new InvalidDataException("Word drawing position is missing.");
                string origin = (string?)position.Attribute("relativeFrom") ?? throw new InvalidDataException("Word drawing origin is missing.");
                XElement offset = position.Element(wp + "posOffset") ?? throw new NotSupportedException("Aligned Word drawing anchors are not supported.");
                return (origin, context.Length(offset.Value, OpenXmlNumericUnit.EnglishMetricUnit));
            }
        }

        private WordShape Shape(XElement shape, string part, double width, double height, WordRunFormat format)
        {
            XNamespace wps = WordShapeNamespace;
            XElement properties = shape.Element(wps + "spPr") ?? throw new InvalidDataException("Word shape properties are missing.");
            XElement geometry = properties.Elements().SingleOrDefault(item => item.Name.LocalName == "prstGeom")
                ?? throw new NotSupportedException("Custom Word shape geometry is not supported.");
            XNamespace a = geometry.Name.Namespace;
            bool rounded = (string?)geometry.Attribute("prst") switch
            {
                "rect" => false,
                "roundRect" when geometry.Element(a + "avLst")?.HasElements != true => true,
                _ => throw new NotSupportedException("Unsupported Word shape geometry.")
            };
            XElement? transform = properties.Element(a + "xfrm");
            if (transform?.Attributes().Any(attribute => attribute.Name.LocalName is "rot" or "flipH" or "flipV" && attribute.Value is not ("0" or "false")) == true)
            { throw new NotSupportedException("Rotated or reflected Word shapes are not supported."); }
            XElement? style = shape.Element(wps + "style");
            XElement? fillReference = style?.Element(a + "fillRef"), lineReference = style?.Element(a + "lnRef");
            XElement? fill = Fill(properties) ?? ThemeStyle(fillReference, "fillStyleLst", a);
            XElement? line = properties.Element(a + "ln") ?? ThemeStyle(lineReference, "lnStyleLst", a);
            Rgba32? background = Paint(fill, fillReference, a), stroke = Paint(Fill(line), lineReference, a);
            XElement? body = shape.Element(wps + "bodyPr");
            if ((string?)body?.Attribute("vert") is not (null or "horz") || (string?)body?.Attribute("numCol") is not (null or "1"))
            { throw new NotSupportedException("Vertical or multi-column Word shape text is not supported."); }
            (double Left, double Right, double Top, double Bottom) insets =
                (Emu(body, "lIns", 7.2), Emu(body, "rIns", 7.2), Emu(body, "tIns", 3.6), Emu(body, "bIns", 3.6));
            XElement? text = shape.Element(wps + "txbx")?.Element(W + "txbxContent");
            IReadOnlyList<WordBlock> blocks = [];
            if (text is not null)
            {
                if (++_shapeDepth > 16) { throw new InvalidDataException("Word shapes exceed their nesting limit."); }
                try { blocks = Blocks(text, part); }
                finally { _shapeDepth--; }
            }
            return new(width, height, rounded, background, stroke, Emu(line, "w", 1), blocks,
                insets, (string?)body?.Attribute("anchor") ?? "t", format);
        }

        private XElement? ThemeStyle(XElement? reference, string name, XNamespace a)
        {
            int index = WordReadContext.Integer((string?)reference?.Attribute("idx") ?? "0");
            if (index == 0) { return null; }
            _drawingTheme ??= context.RelatedXml(main, "theme") ?? throw new InvalidDataException("Word drawing theme is missing.");
            return _drawingTheme.Element(a + "themeElements")?.Element(a + "fmtScheme")?.Element(a + name)?.Elements().ElementAtOrDefault(index - 1)
                ?? throw new InvalidDataException("Word drawing style reference is invalid.");
        }

        private Rgba32? Paint(XElement? fill, XElement? reference, XNamespace a)
        {
            if (fill is null || fill.Name == a + "noFill") { return null; }
            if (fill.Name != a + "solidFill") { throw new NotSupportedException("Unsupported Word shape paint: " + fill.Name.LocalName); }
            return Color(fill.Elements().Single(), reference, a);
        }

        private Rgba32 Color(XElement node, XElement? reference, XNamespace a)
        {
            if (node.HasElements) { throw new NotSupportedException("Word drawing color adjustments are not supported."); }
            string? value = (string?)node.Attribute("val");
            switch (node.Name.LocalName)
            {
                case "schemeClr":
                    if (value == "phClr")
                    {
                        XElement color = reference?.Elements().SingleOrDefault() ?? throw new InvalidDataException("Word placeholder color is missing.");
                        if ((string?)color.Attribute("val") == "phClr") { throw new InvalidDataException("Recursive Word placeholder color."); }
                        return Color(color, null, a);
                    }
                    _drawingTheme ??= context.RelatedXml(main, "theme") ?? throw new InvalidDataException("Word drawing theme is missing.");
                    XElement scheme = _drawingTheme.Element(a + "themeElements")?.Element(a + "clrScheme")?.Elements()
                        .SingleOrDefault(item => item.Name.LocalName == value)?.Elements().SingleOrDefault()
                        ?? throw new InvalidDataException("Word theme color is missing.");
                    if (scheme.Name == a + "schemeClr") { throw new InvalidDataException("Invalid Word theme color."); }
                    return Color(scheme, null, a);
                case "srgbClr": break;
                case "sysClr": value = (string?)node.Attribute("lastClr"); break;
                default: throw new NotSupportedException("Unsupported Word drawing color: " + node.Name.LocalName);
            }
            return WordFormatReader.Color(value) ?? throw new InvalidDataException("Word drawing color is missing.");
        }

        private static XElement? Fill(XElement? parent) => parent?.Elements()
            .FirstOrDefault(item => item.Name.LocalName is "noFill" or "solidFill" or "gradFill" or "blipFill" or "pattFill" or "grpFill");

        private double Emu(XElement? item, string name, double defaultValue = 0) =>
            (string?)item?.Attribute(name) is string value ? context.Length(value, OpenXmlNumericUnit.EnglishMetricUnit) : defaultValue;
    }
}

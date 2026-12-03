// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Word;
using Mediana.Drawing;
using System.Numerics;
using System.Xml.Linq;
using static Mediana.Documents.OpenDocument.OpenDocumentXml;
using static Mediana.Documents.OpenDocument.OpenDocumentTransforms;

namespace Mediana.Documents.OpenDocument
{
    internal class OpenDocumentSlides(OpenDocumentPackage package, OpenDocumentTextLayout text,
        WordReaderOptions limits, WordLayoutOptions settings)
    {
        private readonly HashSet<string> _warnings = new(StringComparer.Ordinal);
        private int _shapes;
        private int _commands;

        internal (WordLayout Layout, Rgba32? Background) Build(int index)
        {
            XElement page = package.Body.Elements(Draw + "page").ElementAtOrDefault(index) ?? throw new ArgumentOutOfRangeException(nameof(index));
            string? master = (string?)page.Attribute(Draw + "master-page-name");
            WordPageGeometry geometry = package.Styles.Geometry(master);
            WordFonts fonts = new(settings, _warnings, package.Token);
            WordFlowBuilder flow = new(new WordTextLayouter(fonts, package.Token), package.Token);
            List<WordPaint> commands = [];
            foreach (XElement element in page.Elements()) { DrawShape(element, flow, commands, 0); }
            WordPageSize size = new(geometry.Width, geometry.Height);
            string? style = (string?)page.Attribute(Draw + "style-name");
            XName properties = Style + "drawing-page-properties";
            Rgba32? background = package.Styles.Property("drawing-page", style, properties, Draw + "fill") switch
            {
                null or "none" => null,
                "solid" => ReadColor("drawing-page", style, properties, Draw + "fill-color"),
                _ => throw new NotSupportedException("Unsupported OpenDocument slide background fill.")
            };
            return (new([new(size, commands.AsReadOnly())], Array.AsReadOnly(_warnings.ToArray())), background);
        }

        private void DrawShape(XElement item, WordFlowBuilder flow, List<WordPaint> output, int depth)
        {
            package.Token.ThrowIfCancellationRequested();
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            if (++_shapes > limits.MaximumBlocks || depth >= limits.Package.MaximumXmlDepth)
            { throw new InvalidDataException("OpenDocument slide exceeds its drawing structure limit."); }
            if (item.Name.Namespace != Draw)
            {
                if (item.Name.LocalName is "notes" or "forms" or "animations") { return; }
                throw new NotSupportedException("Unsupported OpenDocument slide element: " + item.Name.LocalName);
            }
            Matrix3x2 transform = Parse((string?)item.Attribute(Draw + "transform"));
            if (item.Name == Draw + "g")
            {
                List<WordPaint> group = [];
                foreach (XElement child in item.Elements()) { DrawShape(child, flow, group, depth + 1); }
                output.Add(new WordTransformPaint(group.AsReadOnly(), transform));
                return;
            }
            string family = item.Attribute(XName.Get("style-name", "urn:oasis:names:tc:opendocument:xmlns:presentation:1.0")) is not null
                ? "presentation" : "graphic";
            string? style = family == "graphic" ? (string?)item.Attribute(Draw + "style-name")
                : (string?)item.Attribute(XName.Get("style-name", "urn:oasis:names:tc:opendocument:xmlns:presentation:1.0"));
            List<WordPaint> shape = [];
            if (item.Name == Draw + "line")
            {
                VectorPath line = new VectorPath().MoveTo(F(Length(item, Svg + "x1")), F(Length(item, Svg + "y1")))
                    .LineTo(F(Length(item, Svg + "x2")), F(Length(item, Svg + "y2")));
                Outline(shape, line, family, style);
            }
            else
            {
                double width = WordFormatReader.Positive(Length(item, Svg + "width")), height = WordFormatReader.Positive(Length(item, Svg + "height"));
                transform = Matrix3x2.CreateTranslation(F(Length(item, Svg + "x")), F(Length(item, Svg + "y"))) * transform;
                switch (item.Name.LocalName)
                {
                    case "rect":
                        Outline(shape, new VectorPath().RoundedRectangle(0, 0, F(width), F(height), F(Length(item, Draw + "corner-radius"))), family, style);
                        break;
                    case "ellipse" or "circle":
                        Outline(shape, Ellipse(F(width), F(height)), family, style);
                        break;
                    case "polygon" or "polyline":
                        Outline(shape, Polygon(item, width, height), family, style);
                        break;
                    case "frame":
                        if (item.Element(Draw + "image") is not null) { shape.Add(new WordImagePaint(text.Picture(item, new()), 0, 0)); }
                        else if (item.Element(Draw + "text-box") is null)
                        { throw new NotSupportedException("Unsupported OpenDocument slide frame content."); }
                        break;
                    default: throw new NotSupportedException("Unsupported OpenDocument slide shape: " + item.Name.LocalName);
                }
                DrawText(item, family, style, flow, shape, width, height);
            }
            if (shape.Count != 0) { output.Add(new WordTransformPaint(shape.AsReadOnly(), transform)); }
        }

        private void DrawText(XElement item, string family, string? style, WordFlowBuilder flow, List<WordPaint> output,
            double width, double height)
        {
            XElement parent = item.Element(Draw + "text-box") ?? item;
            XElement[] blocks = parent.Elements().Where(node => node.Name == Text + "p" || node.Name == Text + "h").ToArray();
            if (blocks.Length == 0) { return; }
            XName graphics = Style + "graphic-properties";
            double left = Padding("left"), right = Padding("right"), top = Padding("top"), bottom = Padding("bottom");
            double innerWidth = Math.Max(0, width - left - right);
            WordRunFormat inherited = text.Run(new(), family, style);
            (IReadOnlyList<WordPaint> commands, double used) = WordFlowBuilder.Stack(flow.Build(text.Blocks(blocks, inherited), innerWidth));
            double space = Math.Max(0, height - top - bottom - used);
            top += package.Styles.Property(family, style, graphics, Draw + "textarea-vertical-align") switch
            {
                null or "top" => 0,
                "middle" => space / 2,
                "bottom" => space,
                _ => throw new NotSupportedException("Unsupported OpenDocument slide text alignment.")
            };
            output.Add(new WordGroupPaint(commands, left, top));

            double Padding(string edge) => package.Styles.Property(family, style, graphics, Fo + "padding-" + edge) is string value
                ? Math.Max(0, Points(value)) : 0;
        }

        private void Outline(List<WordPaint> paint, VectorPath path, string family, string? style)
        {
            if (path.CommandCount > settings.MaximumPathCommands - _commands)
            { throw new InvalidDataException("OpenDocument slide exceeds MaximumPathCommands."); }
            _commands += path.CommandCount;
            XName graphics = Style + "graphic-properties";
            Rgba32? fill = package.Styles.Property(family, style, graphics, Draw + "fill") switch
            {
                null or "none" => null,
                "solid" => ReadColor(family, style, graphics, Draw + "fill-color"),
                _ => throw new NotSupportedException("Unsupported OpenDocument shape fill.")
            };
            string? mode = package.Styles.Property(family, style, graphics, Draw + "stroke");
            Rgba32? stroke = mode switch
            {
                "none" => null,
                null or "solid" or "dash" => ReadColor(family, style, graphics, Svg + "stroke-color"),
                _ => throw new NotSupportedException("Unsupported OpenDocument shape stroke.")
            };
            paint.Add(new WordShapePaint(path, fill, stroke, 0)
            {
                Pen = stroke is null ? null : OpenDocumentStroke.Read(package.Styles, family, style, mode)
            });
        }

        private Rgba32 ReadColor(string family, string? name, XName property, XName attribute) =>
            Color(package.Styles.Property(family, name, property, attribute) ?? throw new InvalidDataException("OpenDocument paint color is missing."));

        private VectorPath Polygon(XElement item, double width, double height)
        {
            string[] view = Words((string?)item.Attribute(Svg + "viewBox") ?? "");
            string[] points = Words((string?)item.Attribute(Draw + "points") ?? "");
            if (view.Length != 4 || points.Length < 4 || points.Length % 2 != 0 || points.Length / 2 > settings.MaximumPathCommands - _commands)
            { throw new InvalidDataException("Invalid OpenDocument polygon dimensions."); }
            double x = Number(view[0]), y = Number(view[1]), w = WordFormatReader.Positive(Number(view[2])), h = WordFormatReader.Positive(Number(view[3]));
            VectorPath path = new VectorPath().MoveTo(X(points[0]), Y(points[1]));
            for (int i = 2; i < points.Length; i += 2) { path.LineTo(X(points[i]), Y(points[i + 1])); }
            if (item.Name == Draw + "polygon") { path.Close(); }
            return path;

            float X(string value) => F((Number(value) - x) * width / w);
            float Y(string value) => F((Number(value) - y) * height / h);
        }

        private static VectorPath Ellipse(float width, float height)
        {
            float x = width / 2, y = height / 2, dx = x * .55228475f, dy = y * .55228475f;
            return new VectorPath().MoveTo(width, y).CubicTo(width, y + dy, x + dx, height, x, height)
                .CubicTo(x - dx, height, 0, y + dy, 0, y).CubicTo(0, y - dy, x - dx, 0, x, 0)
                .CubicTo(x + dx, 0, width, y - dy, width, y).Close();
        }
    }
}

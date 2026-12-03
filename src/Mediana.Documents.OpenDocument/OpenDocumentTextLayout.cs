// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Word;
using Mediana.Drawing;
using System.Xml.Linq;
using static Mediana.Documents.OpenDocument.OpenDocumentXml;

namespace Mediana.Documents.OpenDocument
{
    internal class OpenDocumentTextLayout(OpenDocumentPackage package, WordReaderOptions options)
    {
        private int _characters;
        private int _blocks;

        internal IReadOnlyList<WordBlock> Blocks(IEnumerable<XElement> nodes, WordRunFormat? inherited = null, int depth = 0)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            if (depth >= options.Package.MaximumXmlDepth) { throw new InvalidDataException("Excessive OpenDocument block nesting."); }
            List<WordBlock> result = [];
            foreach (XElement node in nodes)
            {
                package.Token.ThrowIfCancellationRequested();
                if (node.Name == Text + "p" || node.Name == Text + "h") { result.Add(Paragraph(node, inherited ?? new())); }
                else if (node.Name == Text + "section") { result.AddRange(Blocks(node.Elements(), inherited, depth + 1)); }
                else if (node.Name != Text + "sequence-decls" && node.Name != Text + "user-field-decls"
                    && node.Name != Text + "variable-decls" && node.Name != Office + "annotation")
                { throw new NotSupportedException("Unsupported OpenDocument text block: " + node.Name.LocalName); }
            }
            return result.AsReadOnly();
        }

        internal WordParagraph Plain(string value)
        {
            CountBlock();
            List<WordInline> lines = [];
            Add(lines, value, new());
            return new(lines.AsReadOnly(), new(), new());
        }

        internal WordRunFormat Run(WordRunFormat current, string family, string? name)
        {
            XName section = Style + "text-properties";
            string? font = Find(Style + "font-name"), size = Find(Fo + "font-size");
            double points = size is null ? current.Size : size.EndsWith('%')
                ? current.Size * Mediana.Documents.OpenXml.OpenXmlMeasurement.ToRatio(size) : Points(size);
            return current with
            {
                Family = package.Styles.Family(font, Find(Fo + "font-family"), current.Family),
                Size = WordFormatReader.Positive(points),
                Color = Find(Fo + "color") is string color ? Color(color) : current.Color,
                Bold = Find(Fo + "font-weight") is string weight ? weight is "bold" or "700" : current.Bold,
                Italic = Find(Fo + "font-style") is string italic ? italic is "italic" or "oblique" : current.Italic,
                Underline = Find(Style + "text-underline-style") is string underline ? underline != "none" : current.Underline,
                Strike = Find(Style + "text-line-through-style") is string strike ? strike != "none" : current.Strike
            };

            string? Find(XName attribute) => package.Styles.Property(family, name, section, attribute);
        }

        private WordParagraph Paragraph(XElement node, WordRunFormat inherited)
        {
            CountBlock();
            string? name = (string?)node.Attribute(Text + "style-name");
            XName section = Style + "paragraph-properties";
            string? alignment = Property(Fo + "text-align"), height = Property(Fo + "line-height");
            WordParagraphFormat format = new()
            {
                Alignment = alignment switch
                {
                    null or "start" or "left" => WordAlignment.Left,
                    "end" or "right" => WordAlignment.Right,
                    "center" => WordAlignment.Center,
                    "justify" => WordAlignment.Justify,
                    _ => throw new NotSupportedException("Unsupported OpenDocument paragraph alignment: " + alignment)
                },
                Left = Spacing(Fo + "margin-left"),
                Right = Spacing(Fo + "margin-right"),
                Before = Spacing(Fo + "margin-top"),
                After = Spacing(Fo + "margin-bottom"),
                FirstLine = Spacing(Fo + "text-indent"),
                KeepNext = Property(Fo + "keep-with-next") == "always",
                KeepLines = Property(Fo + "keep-together") == "always",
                PageBreakBefore = Property(Fo + "break-before") == "page"
            };
            if (height is not (null or "normal"))
            {
                bool relative = height.EndsWith('%');
                format = format with
                {
                    LineRule = relative ? WordLineRule.Multiple : WordLineRule.Exact,
                    Line = WordFormatReader.Positive(relative ? Mediana.Documents.OpenXml.OpenXmlMeasurement.ToRatio(height) : Points(height))
                };
            }
            WordRunFormat run = Run(inherited, "paragraph", name);
            List<WordInline> items = [];
            Inlines(node, run, items, 0);
            return new(items.AsReadOnly(), format, run);

            string? Property(XName attribute) => package.Styles.Property("paragraph", name, section, attribute);
            double Spacing(XName attribute) => Property(attribute) is string value ? Points(value) : 0;
        }

        private void Inlines(XElement parent, WordRunFormat inherited, List<WordInline> result, int depth)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            if (depth >= options.Package.MaximumXmlDepth) { throw new InvalidDataException("Excessive OpenDocument text nesting."); }
            foreach (XNode node in parent.Nodes())
            {
                package.Token.ThrowIfCancellationRequested();
                if (node is XText literal) { Add(result, literal.Value, inherited); continue; }
                if (node is not XElement child) { continue; }
                string? name = (string?)child.Attribute(Text + "style-name");
                if (child.Name == Text + "span" || child.Name == Text + "a")
                { Inlines(child, Run(inherited, "text", name), result, depth + 1); }
                else if (child.Name == Text + "s")
                {
                    int count = Repeat(child, Text + "c", Math.Max(1, options.MaximumCharacters - _characters));
                    Add(result, new string(' ', count), inherited);
                }
                else if (child.Name == Text + "tab") { result.Add(new WordTab(inherited)); }
                else if (child.Name == Text + "line-break") { result.Add(new WordBreak(false, inherited)); }
                else if (child.Name == Text + "sequence" || child.Name == Text + "date" || child.Name == Text + "time"
                    || child.Name == Text + "page-number" || child.Name == Text + "chapter")
                { Add(result, child.Value, inherited); }
                else if (child.Name == Draw + "frame")
                {
                    if ((string?)child.Attribute(Text + "anchor-type") != "as-char")
                    { throw new NotSupportedException("Only as-character OpenDocument text images are supported."); }
                    result.Add(Picture(child, inherited));
                }
                else if (child.Name != Office + "annotation" && child.Name != Office + "annotation-end"
                    && child.Name != Text + "bookmark" && child.Name != Text + "bookmark-start" && child.Name != Text + "bookmark-end"
                    && child.Name != Text + "soft-page-break")
                { throw new NotSupportedException("Unsupported OpenDocument inline content: " + child.Name.LocalName); }
            }
        }

        internal WordPicture Picture(XElement frame, WordRunFormat format)
        {
            XElement image = frame.Element(Draw + "image") ?? throw new NotSupportedException("The OpenDocument frame does not contain a picture.");
            string href = (string?)image.Attribute(XLink + "href") ?? throw new NotSupportedException("OpenDocument picture has no package reference.");
            (string path, byte[] bytes) = package.Image(href);
            return new(path, bytes, WordFormatReader.Positive(Length(frame, Svg + "width")),
                WordFormatReader.Positive(Length(frame, Svg + "height")), format, default);
        }

        private void CountBlock()
        {
            if (++_blocks > options.MaximumBlocks) { throw new InvalidDataException("OpenDocument exceeds MaximumBlocks."); }
        }

        private void Add(List<WordInline> items, string value, WordRunFormat format)
        {
            if (value.Length == 0) { return; }
            if (value.Length > options.MaximumCharacters - _characters) { throw new InvalidDataException("OpenDocument exceeds MaximumCharacters."); }
            _characters += value.Length;
            items.Add(new WordText(value, format));
        }
    }
}

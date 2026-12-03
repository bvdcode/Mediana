// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Word;
using System.Xml.Linq;
using static Mediana.Documents.OpenDocument.OpenDocumentXml;

namespace Mediana.Documents.OpenDocument
{
    internal class OpenDocumentStyles
    {
        private readonly Dictionary<(string Family, string Name), XElement> _common = [];
        private readonly Dictionary<(string Family, string Name), XElement> _styles = [];
        private readonly Dictionary<string, XElement> _defaults = new(StringComparer.Ordinal);
        private readonly Dictionary<string, XElement> _layouts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, XElement> _masters = new(StringComparer.Ordinal);
        private readonly Dictionary<string, XElement> _dashes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _families = new(StringComparer.Ordinal);

        internal OpenDocumentStyles(XElement content, XElement? styles)
        {
            if (styles is not null) { Read(styles); }
            Read(content);
        }

        private void Read(XElement root)
        {
            foreach (XElement styles in root.Elements())
            {
                if (styles.Name != Office + "styles" && styles.Name != Office + "automatic-styles"
                    && styles.Name != Office + "master-styles" && styles.Name != Office + "font-face-decls") { continue; }
                foreach (XElement item in styles.Elements())
                {
                    string? family = (string?)item.Attribute(Style + "family"), name = (string?)item.Attribute(Style + "name");
                    if (item.Name == Style + "default-style" && family is not null) { _defaults[family] = item; }
                    if (item.Name == Draw + "stroke-dash" && (string?)item.Attribute(Draw + "name") is string dash)
                    { _dashes[dash] = item; }
                    if (name is null) { continue; }
                    if (item.Name == Style + "style" && family is not null)
                    {
                        (styles.Name == Office + "styles" ? _common : _styles)[(family, name)] = item;
                    }
                    else if (item.Name == Style + "page-layout") { _layouts[name] = item; }
                    else if (item.Name == Style + "master-page") { _masters[name] = item; }
                    else if (item.Name == Style + "font-face" && (string?)item.Attribute(Svg + "font-family") is string font)
                    { _families[name] = font.Trim('\'', '"'); }
                }
            }
        }

        internal string? Property(string family, string? name, XName section, XName attribute)
        {
            HashSet<XElement>? visited = null;
            for (int depth = 0; name is not null; depth++)
            {
                XElement? entry = (depth == 0 ? _styles.GetValueOrDefault((family, name)) : null) ?? _common.GetValueOrDefault((family, name));
                if (entry is null) { break; }
                if (depth > 0 && !(visited ??= []).Add(entry)) { throw new InvalidDataException("Cyclic OpenDocument style inheritance."); }
                if ((string?)entry.Element(section)?.Attribute(attribute) is string found) { return found; }
                name = (string?)entry.Attribute(Style + "parent-style-name");
            }
            return (string?)_defaults.GetValueOrDefault(family)?.Element(section)?.Attribute(attribute);
        }

        internal XElement Dash(string name) => _dashes.GetValueOrDefault(name)
            ?? throw new InvalidDataException("Missing OpenDocument dash style: " + name);

        internal string? MasterFor(string family, string? style)
        {
            if (style is null) { return null; }
            XElement? entry = _styles.GetValueOrDefault((family, style)) ?? _common.GetValueOrDefault((family, style));
            return (string?)entry?.Attribute(Style + "master-page-name");
        }

        internal WordPageGeometry Geometry(string? master, WordPageSize? sheetPage = null)
        {
            XElement? page = master is string name
                ? _masters.GetValueOrDefault(name) ?? throw new InvalidDataException("Missing OpenDocument master page: " + name)
                : _masters.Values.FirstOrDefault();
            if ((string?)page?.Attribute(Style + "page-layout-name") is not string layout
                || !_layouts.TryGetValue(layout, out XElement? definition))
            { throw new InvalidDataException("OpenDocument page layout is missing."); }
            XElement? properties = definition.Element(Style + "page-layout-properties");
            double width = Length(properties, Fo + "page-width", sheetPage?.Width ?? 0);
            double height = Length(properties, Fo + "page-height", sheetPage?.Height ?? 0);
            double margin = Length(properties, Fo + "margin");
            WordPageGeometry geometry = new(width, height, Length(properties, Fo + "margin-left", margin),
                Length(properties, Fo + "margin-right", margin), Length(properties, Fo + "margin-top", margin),
                Length(properties, Fo + "margin-bottom", margin), 0, 0);
            if (width <= 0 || height <= 0 || geometry.Left < 0 || geometry.Right < 0 || geometry.Top < 0 || geometry.Bottom < 0
                || geometry.Left + geometry.Right >= width || geometry.Top + geometry.Bottom >= height)
            { throw new InvalidDataException("Invalid OpenDocument page geometry."); }
            return geometry;
        }

        internal string Family(string? declared, string? literal, string current) => literal?.Trim('\'', '"')
            ?? (declared is null ? current : _families.GetValueOrDefault(declared, declared));
    }
}

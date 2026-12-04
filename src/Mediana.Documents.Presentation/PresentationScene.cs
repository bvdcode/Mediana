// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OpenXml;
using System.Xml.Linq;
namespace Mediana.Documents.Presentation
{
    internal class PresentationScene
    {
        private readonly IReadOnlyList<PresentationPart> _parts;
        internal PresentationPart Slide { get; }
        internal PresentationPart? Layout { get; }
        internal PresentationPart? Master { get; }
        internal PresentationTheme Theme { get; }
        internal XElement Defaults { get; }
        private PresentationScene(PresentationPart slide, PresentationPart? layout, PresentationPart? master, PresentationPart? themePart, XElement defaults)
        {
            Slide = slide;
            Layout = layout;
            Master = master;
            Theme = new(themePart?.Root, Master?.Root, Slide.Root);
            _parts = new[] { Slide, Layout, Master, themePart }.OfType<PresentationPart>().ToArray();
            Defaults = defaults;
        }

        internal static async ValueTask<PresentationScene> LoadAsync(PresentationDocument document, int index, CancellationToken token)
        {
            PresentationPart slide = await document.ReadPartAsync(document.Slides[index].PartName, "sld", token).ConfigureAwait(false);
            PresentationPart? layout = await RelatedAsync(slide, "slideLayout", "sldLayout").ConfigureAwait(false);
            PresentationPart? master = layout is null ? null : await RelatedAsync(layout, "slideMaster", "sldMaster").ConfigureAwait(false);
            OpenXmlRelationship? theme = master?.Relationships.SingleOrDefault(item => OpenXmlNamespaces.IsOfficeRelationship(item.Type, "theme"));
            PresentationPart? themePart = theme is null ? null : await document.ReadThemeAsync(OpenXmlPackage.Resolve(master!.Name, theme), token).ConfigureAwait(false);
            return new(slide, layout, master, themePart, document.Defaults);

            async ValueTask<PresentationPart?> RelatedAsync(PresentationPart source, string relationship, string root)
            {
                OpenXmlRelationship? link = source.Relationships.SingleOrDefault(item => OpenXmlNamespaces.IsOfficeRelationship(item.Type, relationship));
                if (link is null) { return null; }
                return await document.ReadPartAsync(OpenXmlPackage.Resolve(source.Name, link), root, token).ConfigureAwait(false);
            }
        }
        internal PresentationPart SourceOf(XElement element)
        {
            XElement root = element.AncestorsAndSelf().Last();
            return _parts.FirstOrDefault(part => ReferenceEquals(part.Root, root))
                ?? throw new InvalidDataException("Presentation resource has no owning part.");
        }
        internal IReadOnlyList<XElement> ShapeChain(XElement shape)
        {
            List<XElement> chain = [shape];
            XElement? ph = PresentationXml.Placeholder(shape);
            if (ph is null) { return chain; }
            XElement? layout = Find(Layout, ph, true);
            if (layout is not null) { chain.Add(layout); }
            XElement? master = Find(Master, layout is null ? ph : PresentationXml.Placeholder(layout)!, false);
            if (master is not null) { chain.Add(master); }
            return chain;
        }
        private static XElement? Find(PresentationPart? part, XElement ph, bool byIndex)
        {
            string index = (string?)ph.Attribute("idx") ?? "0", type = (string?)ph.Attribute("type") ?? "obj";
            return part?.Tree?.Elements().FirstOrDefault(item => PresentationXml.Placeholder(item) is XElement candidate
                && (byIndex ? ((string?)candidate.Attribute("idx") ?? "0") == index
                    : ((string?)candidate.Attribute("type") ?? "obj") == type));
        }
    }
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OpenXml;
using System.Xml.Linq;
namespace Mediana.Documents.Presentation
{
    /// <summary>A single-consumer presentation. Rendering and text extraction use selected slides only.</summary>
    public partial class PresentationDocument : IDisposable, IAsyncDisposable, IDocumentTextSource
    {
        private OpenXmlPackage? _package;
        private readonly bool _ownsPackage;
        private readonly Dictionary<string, PresentationPart> _sharedParts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PresentationPart> _themes = new(StringComparer.Ordinal);
        private readonly XElement? _slideSize;
        private readonly string _mainPart;
        private readonly OpenXmlRelationship? _tableStyles;
        private (double Width, double Height)? _dimensions;
        internal PresentationReaderOptions Options { get; }
        internal XElement Defaults { get; }
        /// <summary>Slide width in points. Requires valid declared slide dimensions.</summary>
        /// <exception cref="InvalidDataException">Slide dimensions are missing or invalid.</exception>
        public double Width => Dimensions.Width;
        /// <summary>Slide height in points. Requires valid declared slide dimensions.</summary>
        /// <exception cref="InvalidDataException">Slide dimensions are missing or invalid.</exception>
        public double Height => Dimensions.Height;
        public IReadOnlyList<PresentationSlideInfo> Slides { get; }
        internal OpenXmlPackage Package => _package ?? throw new ObjectDisposedException(nameof(PresentationDocument));
        internal PresentationDocument(OpenXmlPackage package, string main, PresentationReaderOptions options, bool ownsPackage, CancellationToken token)
            : this(package, main, options, ownsPackage, Root(package, main, token), package.ReadRelationships(main, token), token)
        {
        }

        internal static async ValueTask<PresentationDocument> OpenAsync(OpenXmlPackage package, string main, PresentationReaderOptions options,
            bool ownsPackage, CancellationToken token)
        {
            CheckDocument(package, main, options);
            XElement root = (await package.ReadXmlAsync(main, token).ConfigureAwait(false)).Root ?? throw new InvalidDataException("Empty presentation.");
            IReadOnlyList<OpenXmlRelationship> relationships = await package.ReadRelationshipsAsync(main, token).ConfigureAwait(false);
            return new(package, main, options, ownsPackage, root, relationships, token);
        }

        private static XElement Root(OpenXmlPackage package, string main, CancellationToken token)
        {
            CheckContentType(package, main);
            return package.ReadXml(main, token).Root ?? throw new InvalidDataException("Empty presentation.");
        }

        private static void CheckContentType(OpenXmlPackage package, string main)
        {
            if (package.ContentType(main) != PresentationReader.DocumentContentType) { throw new NotSupportedException("The OPC main part is not a PPTX presentation."); }
        }

        private static void CheckDocument(OpenXmlPackage package, string main, PresentationReaderOptions options)
        {
            if (options.MaximumSlides <= 0 || options.MaximumShapes <= 0 || options.MaximumGlyphs <= 0) { throw new ArgumentOutOfRangeException(nameof(options)); }
            CheckContentType(package, main);
        }

        private PresentationDocument(OpenXmlPackage package, string main, PresentationReaderOptions options, bool ownsPackage,
            XElement root, IReadOnlyList<OpenXmlRelationship> relations, CancellationToken token)
        {
            CheckDocument(package, main, options);
            _package = package; _ownsPackage = ownsPackage; Options = options;
            _mainPart = main;
            XNamespace p = root.Name.Namespace;
            if (root.Name.LocalName != "presentation" || p != OpenXmlNamespaces.Presentation && p != OpenXmlNamespaces.StrictPresentation)
            { throw new InvalidDataException("Invalid PresentationML root."); }
            _slideSize = root.Element(p + "sldSz") is XElement size ? new XElement(size) : null;
            Defaults = root.Element(p + "defaultTextStyle") ?? new XElement(p + "defaultTextStyle");
            Dictionary<string, OpenXmlRelationship> relationships = relations.ToDictionary(item => item.Id, StringComparer.Ordinal);
            _tableStyles = relationships.Values.FirstOrDefault(item => OpenXmlNamespaces.IsOfficeRelationship(item.Type, "tableStyles"));
            HashSet<string> ids = new(StringComparer.Ordinal);
            List<PresentationSlideInfo> slides = [];
            foreach (XElement entry in root.Element(p + "sldIdLst")?.Elements(p + "sldId") ?? [])
            {
                token.ThrowIfCancellationRequested();
                if (slides.Count >= options.MaximumSlides) { throw new InvalidDataException("Presentation exceeds MaximumSlides."); }
                string id = PresentationXml.RelationId(entry, "id");
                if (!ids.Add(id) || !relationships.TryGetValue(id, out OpenXmlRelationship? relation)
                    || !OpenXmlNamespaces.IsOfficeRelationship(relation.Type, "slide")) { throw new InvalidDataException("Invalid presentation slide relationship."); }
                slides.Add(new(slides.Count, package.CanonicalPart(OpenXmlPackage.Resolve(main, relation))));
            }
            Slides = slides.AsReadOnly();
        }

        internal async ValueTask<XElement?> ReadTableStylesAsync(CancellationToken token)
        {
            if (_tableStyles is null) { return null; }
            string part = OpenXmlPackage.Resolve(_mainPart, _tableStyles);
            return Package.ContainsPart(part) ? (await Package.ReadXmlAsync(part, token).ConfigureAwait(false)).Root : null;
        }
        private (double Width, double Height) Dimensions
        {
            get
            {
                if (_dimensions is { } dimensions) { return dimensions; }
                XElement size = _slideSize ?? throw new InvalidDataException("Presentation slide size is missing.");
                double width = PresentationXml.Points(size, "cx"), height = PresentationXml.Points(size, "cy");
                if (width <= 0 || height <= 0) { throw new InvalidDataException("Invalid presentation slide size."); }
                dimensions = (width, height);
                _dimensions = dimensions;
                return dimensions;
            }
        }
        internal async ValueTask<PresentationPart> ReadPartAsync(string name, string rootName, CancellationToken token)
        {
            _ = Package;
            if (rootName != "sld" && _sharedParts.TryGetValue(name, out PresentationPart? cached)) { return cached; }
            XElement root = (await Package.ReadXmlAsync(name, token).ConfigureAwait(false)).Root ?? throw new InvalidDataException("Empty presentation part.");
            if (root.Name.LocalName != rootName || root.Name.Namespace != OpenXmlNamespaces.Presentation && root.Name.Namespace != OpenXmlNamespaces.StrictPresentation)
            { throw new InvalidDataException("Invalid presentation part root: " + rootName); }
            PresentationPart result = new(name, root, await Package.ReadRelationshipsAsync(name, token).ConfigureAwait(false));
            if (rootName != "sld") { _sharedParts.Add(name, result); }
            return result;
        }
        internal async ValueTask<PresentationPart> ReadThemeAsync(string name, CancellationToken token)
        {
            _ = Package;
            token.ThrowIfCancellationRequested();
            if (_themes.TryGetValue(name, out PresentationPart? cached)) { return cached; }
            XElement root = (await Package.ReadXmlAsync(name, token).ConfigureAwait(false)).Root ?? throw new InvalidDataException("Empty presentation theme.");
            if (root.Name.LocalName != "theme" || root.Name.Namespace != OpenXmlNamespaces.Drawing && root.Name.Namespace != OpenXmlNamespaces.StrictDrawing)
            { throw new InvalidDataException("Invalid presentation theme root."); }
            PresentationPart result = new(name, root, await Package.ReadRelationshipsAsync(name, token).ConfigureAwait(false));
            _themes.Add(name, result);
            return result;
        }
        internal void CheckSlide(int index)
        {
            _ = Package;
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Slides.Count);
        }
        public void Dispose() { if (_ownsPackage) { _package?.Dispose(); } _package = null; _sharedParts.Clear(); _themes.Clear(); }

        public async ValueTask DisposeAsync()
        {
            OpenXmlPackage? package = _package;
            _package = null;
            _sharedParts.Clear();
            _themes.Clear();
            if (_ownsPackage && package is not null) { await package.DisposeAsync().ConfigureAwait(false); }
        }
    }
}

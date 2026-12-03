// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OpenXml;
using System.Xml.Linq;

namespace Mediana.Documents.OpenDocument
{
    internal class OpenDocumentPackage : IDisposable
    {
        private const string ContentPart = "content.xml";
        private readonly ReadOnlyMemoryStream _stream;
        private readonly OfficeZipArchive _archive;
        private readonly Dictionary<string, byte[]> _images = new(StringComparer.Ordinal);
        internal OpenDocumentKind Kind { get; }
        internal XElement Body { get; }
        internal OpenDocumentStyles Styles { get; }
        internal CancellationToken Token { get; }

        internal OpenDocumentPackage(ReadOnlyMemory<byte> input, OpenXmlPackageOptions options, CancellationToken token)
        {
            Token = token;
            if (options.MaximumInputBytes <= 0 || options.MaximumParts <= 0 || options.MaximumPartBytes <= 0
                || options.MaximumUncompressedBytes <= 0 || options.MaximumXmlDepth <= 0 || options.MaximumXmlElements <= 0)
            { throw new ArgumentOutOfRangeException(nameof(options)); }
            if (input.Length > options.MaximumInputBytes) { throw new InvalidDataException("OpenDocument exceeds MaximumInputBytes."); }
            Kind = OpenDocumentXml.Kind(OfficeZipMediaType.OpenDocument(input.Span));
            if (Kind == OpenDocumentKind.Unknown) { throw new NotSupportedException("Unsupported OpenDocument package media type."); }
            _stream = new(input);
            OfficeZipArchive? archive = null;
            bool completed = false;
            try
            {
                archive = new(_stream, options, "OpenDocument", StringComparer.Ordinal, token);
                if (OpenDocumentXml.Kind(archive.ReadPart("mimetype", token, maximumBytes: OfficeZipMediaType.ProbeLength)) != Kind)
                { throw new InvalidDataException("Mismatched OpenDocument package media type."); }
                XElement manifest = archive.ReadXml("META-INF/manifest.xml", token).Root ?? throw new InvalidDataException("OpenDocument manifest is empty.");
                if (manifest.Descendants(OpenDocumentXml.Manifest + "encryption-data").Any())
                { throw new NotSupportedException("The OpenDocument package contains encrypted parts."); }
                XElement content = archive.ReadXml(ContentPart, token).Root ?? throw new InvalidDataException("OpenDocument content is empty.");
                Body = content.Element(OpenDocumentXml.Office + "body")?.Element(OpenDocumentXml.BodyName(Kind))
                    ?? throw new InvalidDataException("The OpenDocument content does not match its media type.");
                XElement? styles = archive.ContainsPart("styles.xml") ? archive.ReadXml("styles.xml", token).Root : null;
                Styles = new(content, styles);
                _archive = archive;
                completed = true;
            }
            finally
            {
                if (!completed) { archive?.Dispose(); _stream.Dispose(); }
            }
        }

        internal (string Name, byte[] Bytes) Image(string href)
        {
            string name = OpenXmlPartName.Resolve(ContentPart, href);
            if (!_images.TryGetValue(name, out byte[]? data))
            {
                data = _archive.ReadPart(name, Token);
                _images.Add(name, data);
            }
            return (name, data);
        }

        public void Dispose()
        {
            _archive.Dispose();
            _stream.Dispose();
        }
    }
}

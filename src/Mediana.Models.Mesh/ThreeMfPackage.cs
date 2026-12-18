// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OpenXml;
using System.Xml.Linq;
using System.Xml;

namespace Mediana.Models.Mesh
{
    internal class ThreeMfPackage(OpenXmlPackage package, ThreeMfReaderOptions options)
    {
        internal const string ModelRelationship = "http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel";
        internal const string ThumbnailRelationship = "http://schemas.openxmlformats.org/package/2006/relationships/metadata/thumbnail";

        internal static OpenXmlPackageOptions PackageOptions(ThreeMfReaderOptions options) => new()
        {
            MaximumInputBytes = options.MaxInputBytes,
            MaximumParts = options.MaxArchiveEntries,
            MaximumPartBytes = options.MaxPartBytes,
            MaximumUncompressedBytes = options.MaxUncompressedBytes,
            MaximumXmlDepth = options.MaxXmlDepth,
            MaximumXmlElements = options.MaxXmlElements
        };

        internal string CanonicalPart(string path) => package.CanonicalPart(path);

        internal ValueTask<byte[]> ReadBytesAsync(string path, int maximum, CancellationToken token) =>
            package.ReadPartAsync(path, token, Math.Min(maximum, options.MaxPartBytes));

        internal void ValidateRoot(string path, CancellationToken token)
        {
            ValidateContentType(path);
            try
            {
                using XmlReader reader = package.OpenXmlReader(path, token, options.MaxPartBytes);
                if (!reader.IsStartElement("model", ThreeMfReader.Core.NamespaceName))
                {
                    throw new InvalidDataException("Invalid 3MF model root.");
                }
            }
            catch (XmlException exception)
            {
                throw InvalidXml(path, exception);
            }
        }

        private void ValidateContentType(string path)
        {
            if (package.ContentType(path) != ThreeMfReader.ModelContentType) { throw new InvalidDataException("Invalid 3MF model-part content type."); }
        }

        private static InvalidDataException InvalidXml(string path, XmlException exception)
        {
            System.Diagnostics.Trace.TraceError("{0}", exception);
            return new InvalidDataException("Invalid XML in 3MF model part: " + path, exception);
        }

        internal async ValueTask<XDocument> ReadXmlAsync(string path, CancellationToken token)
        {
            ValidateContentType(path);
            try
            {
                return await package.ReadXmlAsync(path, token, options.MaxPartBytes).ConfigureAwait(false);
            }
            catch (XmlException exception)
            {
                throw InvalidXml(path, exception);
            }
        }

        internal async ValueTask<string?> FindRootRelationshipAsync(string type, bool required, CancellationToken token)
        {
            IReadOnlyList<OpenXmlRelationship> relationships = await package.ReadRelationshipsAsync("", token).ConfigureAwait(false);
            OpenXmlRelationship[] matches = relationships.Where(item => item.Type == type).ToArray();
            if (matches.Length == 0 && !required) { return null; }
            if (matches.Length != 1 || matches[0].External) { throw new InvalidDataException("3MF requires one internal relationship of the requested type."); }
            return CanonicalPart(OpenXmlPackage.Resolve("", matches[0]));
        }

        internal async ValueTask<HashSet<string>> ModelReferencesAsync(string part, CancellationToken token)
        {
            HashSet<string> references = new(StringComparer.OrdinalIgnoreCase);
            foreach (OpenXmlRelationship relationship in await package.ReadRelationshipsAsync(part, token).ConfigureAwait(false))
            {
                if (relationship.Type != ModelRelationship) { continue; }
                if (relationship.External) { throw new InvalidDataException("External 3MF model relationships are unsupported."); }
                references.Add(CanonicalPart(OpenXmlPackage.Resolve(part, relationship)));
            }
            return references;
        }

        internal static string Resolve(string sourcePart, string target) => OpenXmlPackage.Resolve(sourcePart, new("", "", target, false));
    }
}

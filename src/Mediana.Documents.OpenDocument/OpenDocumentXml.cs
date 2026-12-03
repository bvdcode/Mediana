// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OpenXml;
using Mediana.Drawing;
using System.Globalization;
using System.Xml.Linq;

namespace Mediana.Documents.OpenDocument
{
    internal static class OpenDocumentXml
    {
        internal static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        internal static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        internal static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        internal static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        internal static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
        internal static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
        internal static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        internal static readonly XNamespace Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
        internal static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

        internal static OpenDocumentKind Kind(ReadOnlySpan<byte> mime) => mime switch
        {
            _ when mime.SequenceEqual("application/vnd.oasis.opendocument.text"u8) => OpenDocumentKind.Text,
            _ when mime.SequenceEqual("application/vnd.oasis.opendocument.spreadsheet"u8) => OpenDocumentKind.Spreadsheet,
            _ when mime.SequenceEqual("application/vnd.oasis.opendocument.presentation"u8) => OpenDocumentKind.Presentation,
            _ => OpenDocumentKind.Unknown
        };

        internal static string Identifier(OpenDocumentKind kind) => kind switch
        {
            OpenDocumentKind.Text => "odt",
            OpenDocumentKind.Spreadsheet => "ods",
            OpenDocumentKind.Presentation => "odp",
            _ => throw new NotSupportedException("Unsupported OpenDocument media type.")
        };

        internal static XName BodyName(OpenDocumentKind kind) => kind switch
        {
            OpenDocumentKind.Text => Office + "text",
            OpenDocumentKind.Spreadsheet => Office + "spreadsheet",
            OpenDocumentKind.Presentation => Office + "presentation",
            _ => throw new NotSupportedException("Unsupported OpenDocument document type.")
        };

        internal static double Points(string value)
        {
            if (value == "0") { return 0; }
            if (value.Length < 3 || !char.IsAsciiLetter(value[^1])) { throw new NotSupportedException("OpenDocument requires an absolute length here: " + value); }
            return OpenXmlMeasurement.ToPoints(value, OpenXmlNumericUnit.Twip);
        }

        internal static double Length(XElement? node, XName name, double defaultValue = 0) =>
            (string?)node?.Attribute(name) is string text ? Points(text) : defaultValue;

        internal static int Repeat(XElement node, XName field, int maximum)
        {
            if ((string?)node.Attribute(field) is not string text) { return 1; }
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count <= 0 || count > maximum)
            { throw new InvalidDataException("Invalid OpenDocument repeat count: " + field.LocalName); }
            return count;
        }

        internal static Rgba32 Color(string value)
        {
            if (value.Length != 7 || value[0] != '#' || !uint.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint packed))
            { throw new NotSupportedException("Unsupported OpenDocument color: " + value); }
            return new((byte)(packed >> 16), (byte)(packed >> 8), (byte)packed);
        }
    }
}

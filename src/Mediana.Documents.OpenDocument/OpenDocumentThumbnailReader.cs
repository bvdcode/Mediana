// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OpenXml;

namespace Mediana.Documents.OpenDocument
{
    /// <summary>Reads the saved PNG thumbnail from a packaged ODT, ODS, ODP or ODG document.</summary>
    public static class OpenDocumentThumbnailReader
    {
        private const string MediaTypePart = "mimetype";
        private const string ThumbnailPart = "Thumbnails/thumbnail.png";
        private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];

        /// <summary>Returns the original encoded PNG, or null if the package contains no thumbnail.
        /// Borrows a readable, seekable stream containing the whole package. The package must declare its media type in the mimetype entry.
        /// Only the media type and thumbnail parts are opened. The PNG signature is checked before returning the bytes.</summary>
        public static async ValueTask<byte[]?> ReadAsync(Stream source, OpenXmlPackageOptions? options = null,
            int maximumThumbnailBytes = int.MaxValue, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumThumbnailBytes);
            options ??= new();
            options.Validate(nameof(options));
            if (!source.CanRead || !source.CanSeek) { throw new ArgumentException("OpenDocument input must be readable and seekable.", nameof(source)); }
            cancellationToken.ThrowIfCancellationRequested();
            if (source.Length > options.MaximumInputBytes) { throw new InvalidDataException("OpenDocument exceeds MaximumInputBytes."); }

            using OfficeZipArchive archive = await OfficeZipArchive.OpenAsync(source, options, "OpenDocument", StringComparer.Ordinal,
                cancellationToken).ConfigureAwait(false);
            if (!archive.ContainsPart(MediaTypePart)) { throw new NotSupportedException("The package does not declare an OpenDocument media type."); }
            byte[] mediaType = await archive.ReadPartAsync(MediaTypePart, cancellationToken, OfficeZipMediaType.ProbeLength).ConfigureAwait(false);
            if (OpenDocumentXml.Kind(mediaType) == OpenDocumentKind.Unknown && !mediaType.AsSpan().SequenceEqual("application/vnd.oasis.opendocument.graphics"u8))
            { throw new NotSupportedException("Unsupported OpenDocument package media type."); }

            if (!archive.ContainsPart(ThumbnailPart)) { return null; }
            byte[] png = await archive.ReadPartAsync(ThumbnailPart, cancellationToken, Math.Min(maximumThumbnailBytes, Array.MaxLength)).ConfigureAwait(false);
            if (!png.AsSpan().StartsWith(PngSignature))
            { throw new InvalidDataException("The OpenDocument thumbnail is not a PNG image."); }
            return png;
        }
    }
}

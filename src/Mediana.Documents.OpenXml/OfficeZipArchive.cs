// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Mediana.Documents.OpenXml
{
    internal class OfficeZipArchive : IDisposable
    {
        private readonly OpenXmlPackageOptions _options;
        private readonly string _label;
        private readonly Dictionary<string, ZipArchiveEntry> _parts;
        private ZipArchive? _archive;
        private int _xmlElements;
        private long _readBytes;

        internal OfficeZipArchive(Stream source, OpenXmlPackageOptions options, string label, StringComparer comparer, CancellationToken token)
            : this(new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true), options, label, comparer, token)
        {
        }

        internal static async Task<OfficeZipArchive> OpenAsync(Stream source, OpenXmlPackageOptions options, string label, StringComparer comparer, CancellationToken token)
        {
            ZipArchive archive = await ZipArchive.CreateAsync(source, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: null, token).ConfigureAwait(false);
            return new(archive, options, label, comparer, token);
        }

        private OfficeZipArchive(ZipArchive archive, OpenXmlPackageOptions options, string label, StringComparer comparer, CancellationToken token)
        {
            _options = options;
            _label = label;
            _parts = new(comparer);
            bool completed = false;
            try
            {
                if (archive.Entries.Count > options.MaximumParts) { throw new InvalidDataException($"{label} exceeds MaximumParts."); }
                long total = 0;
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    if (entry.FullName.EndsWith('/')) { continue; }
                    string name = OpenXmlPartName.Resolve("", "/" + entry.FullName);
                    if (name != entry.FullName || !_parts.TryAdd(name, entry))
                    { throw new InvalidDataException($"Duplicate or noncanonical {label} part name."); }
                    if (entry.Length > options.MaximumPartBytes)
                    { throw new InvalidDataException($"{label} part '{name}' exceeds MaximumPartBytes ({entry.Length} bytes, limit {options.MaximumPartBytes})."); }
                    if (entry.Length > options.MaximumUncompressedBytes - total)
                    { throw new InvalidDataException($"{label} package exceeds MaximumUncompressedBytes at part '{name}'."); }
                    total += entry.Length;
                }
                _archive = archive;
                completed = true;
            }
            finally { if (!completed) { archive.Dispose(); } }
        }

        internal bool ContainsPart(string name)
        {
            ObjectDisposedException.ThrowIf(_archive is null, this);
            return _parts.ContainsKey(name);
        }

        internal string CanonicalPart(string name)
        {
            ObjectDisposedException.ThrowIf(_archive is null, this);
            return _parts.TryGetValue(name, out ZipArchiveEntry? part) ? part.FullName
                : throw new InvalidDataException($"{_label} part is missing: " + name);
        }

        internal byte[] ReadPart(string name, CancellationToken cancellationToken = default, int? maximumBytes = null)
        {
            ZipArchiveEntry part = CheckPart(name, cancellationToken, maximumBytes);
            _readBytes += part.Length;
            byte[] data = new byte[checked((int)part.Length)];
            using Stream stream = part.Open();
            int offset = 0;
            while (offset < data.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = stream.Read(data.AsSpan(offset, Math.Min(8192, data.Length - offset)));
                if (count == 0) { throw new InvalidDataException($"Truncated {_label} part."); }
                offset += count;
            }
            if (stream.ReadByte() != -1) { throw new InvalidDataException($"{_label} part exceeds its declared length."); }
            return data;
        }

        internal async ValueTask<byte[]> ReadPartAsync(string name, CancellationToken token, int? maximumBytes = null)
        {
            ZipArchiveEntry part = CheckPart(name, token, maximumBytes);
            byte[] data = new byte[checked((int)part.Length)];
            await using OpenXmlPartStream stream = new(await part.OpenAsync(token).ConfigureAwait(false), part.Length, token);
            await stream.ReadExactlyAsync(data, token).ConfigureAwait(false);
            await stream.VerifyEndAsync(token).ConfigureAwait(false);
            _readBytes += part.Length;
            return data;
        }

        /// <summary>Reads bounded XML with DTD and external entity resolution disabled.</summary>
        internal XDocument ReadXml(string name, CancellationToken cancellationToken = default, int? maximumBytes = null)
        {
            using XmlReader reader = OpenXmlReader(name, cancellationToken, maximumBytes);
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }

        internal async ValueTask<XDocument> ReadXmlAsync(string name, CancellationToken token, int? maximumBytes = null)
        {
            ZipArchiveEntry part = CheckPart(name, token, maximumBytes);
            await using OpenXmlPartStream stream = new(await part.OpenAsync(token).ConfigureAwait(false), part.Length, token);
            int previousElements = _xmlElements;
            bool completed = false;
            try
            {
                using XmlReader reader = CreateXmlReader(stream, token, asynchronous: true);
                XDocument result = await XDocument.LoadAsync(reader, LoadOptions.PreserveWhitespace, token).ConfigureAwait(false);
                _readBytes += part.Length;
                completed = true;
                return result;
            }
            finally { if (!completed) { _xmlElements = previousElements; } }
        }

        /// <summary>Opens bounded streaming XML. Dispose the reader before its package. Early disposal does not drain the part.
        /// The declared part length is reserved against the cumulative read budget before decompression begins.</summary>
        internal XmlReader OpenXmlReader(string name, CancellationToken cancellationToken = default, int? maximumBytes = null)
        {
            ZipArchiveEntry part = CheckPart(name, cancellationToken, maximumBytes);
            _readBytes += part.Length;
            OpenXmlPartStream stream = new(part.Open(), part.Length, cancellationToken);
            bool completed = false;
            try
            {
                XmlReader reader = CreateXmlReader(stream, cancellationToken, asynchronous: false);
                completed = true;
                return reader;
            }
            finally { if (!completed) { stream.Dispose(); } }
        }

        private ZipArchiveEntry CheckPart(string name, CancellationToken cancellationToken, int? maximumBytes)
        {
            ObjectDisposedException.ThrowIf(_archive is null, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (!_parts.TryGetValue(name, out ZipArchiveEntry? part)) { throw new InvalidDataException($"{_label} part is missing: " + name); }
            if (maximumBytes is <= 0) { throw new ArgumentOutOfRangeException(nameof(maximumBytes)); }
            if (maximumBytes is int maximum && part.Length > maximum) { throw new InvalidDataException($"{_label} part exceeds the requested byte limit."); }
            if (part.Length > _options.MaximumUncompressedBytes - _readBytes) { throw new InvalidDataException($"{_label} reads exceed MaximumUncompressedBytes."); }
            return part;
        }

        private BoundedXmlReader CreateXmlReader(Stream stream, CancellationToken token, bool asynchronous)
        {
            XmlReaderSettings settings = new()
            {
                Async = asynchronous,
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = _options.MaximumPartBytes,
                CloseInput = !asynchronous
            };
            return new(XmlReader.Create(stream, settings), _options.MaximumXmlDepth, ConsumeXmlElement, token);
        }

        private void ConsumeXmlElement()
        {
            if (++_xmlElements > _options.MaximumXmlElements) { throw new InvalidDataException($"{_label} XML exceeds its element budget."); }
        }

        public void Dispose()
        {
            _archive?.Dispose();
            _archive = null;
        }
    }
}

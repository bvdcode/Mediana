// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Mediana.Documents.Pdf
{
    internal partial class PdfStorage
    {
        private readonly PdfRangeInput? _range;
        private readonly Dictionary<PdfObject, PdfStreamRange> _ranges = [];
        private int[] _syntaxOffsets = [];

        private PdfStorage(IRandomAccessByteSource source, int length, PdfReaderOptions options)
        {
            Budget = new(options);
            _range = new(source, length, Budget);
        }

        internal static async ValueTask<PdfStorage> OpenAsync(IRandomAccessByteSource source, int length, PdfReaderOptions options, CancellationToken token)
        {
            PdfStorage storage = new(source, length, options);
            PdfRangeInput range = storage.Range;
            byte[] signature = await range.ReadAsync(0, Math.Min(length, 5), token).ConfigureAwait(false);
            if (!signature.AsSpan().StartsWith("%PDF-"u8)) { throw new InvalidDataException("Missing PDF header."); }
            int offset = await storage.FindCrossReferenceAsync(token).ConfigureAwait(false);
            storage.Trailer = await storage.ReadSectionAsync(offset, token).ConfigureAwait(false);
            storage._syntaxOffsets = storage._xref.Values.Where(entry => entry.Kind == 1 && (uint)entry.Offset < length)
                .Select(entry => entry.Offset).Concat(storage._sections).Distinct().Order().ToArray();
            if (storage.Trailer.Get("Encrypt").Kind != PdfValueKind.Null)
            {
                PdfValue encryption = await storage.ResolveAsync(storage.Trailer.Get("Encrypt"), token).ConfigureAwait(false);
                PdfValue identifiers = await storage.ResolveAsync(storage.Trailer.Get("ID"), token).ConfigureAwait(false);
                storage._encryption = PdfStandardEncryption.Open(encryption, identifiers, token);
            }
            return storage;
        }

        private PdfRangeInput Range => _range ?? throw new InvalidOperationException("PDF storage has no range source.");

        private async ValueTask<int> FindCrossReferenceAsync(CancellationToken token)
        {
            int end = Range.Length;
            while (end > 0)
            {
                int start = Math.Max(0, end - 1024);
                byte[] tail = await Range.ReadAsync(start, end - start, token).ConfigureAwait(false);
                int marker = tail.AsSpan().LastIndexOf("startxref"u8);
                if (marker >= 0)
                {
                    int offset = start + marker + 9;
                    return await Range.ReadSyntaxAsync(offset, syntax => syntax.Read().Integer(), token).ConfigureAwait(false);
                }
                if (start == 0) { break; }
                end = start + 8;
            }
            throw new InvalidDataException("Missing PDF cross-reference offset.");
        }

        private async ValueTask<PdfValue> ReadSectionAsync(int offset, CancellationToken token, bool hybrid = false)
        {
            BeginSection(offset);
            (PdfCrossReferenceSection? Table, PdfIndirectHeader Stream) read = await Range.ReadSyntaxAsync(offset, syntax =>
            {
                if (syntax.Word() == "xref") { return ((PdfCrossReferenceSection?)ReadTable(syntax, token), default(PdfIndirectHeader)); }
                syntax.Position = 0;
                return (null, ReadIndirectHeader(syntax, null, token));
            }, token).ConfigureAwait(false);
            PdfCrossReferenceSection section;
            if (read.Table is PdfCrossReferenceSection table) { section = table; }
            else
            {
                if (!read.Stream.Object.HasStream) { throw new InvalidDataException("Expected a PDF cross-reference stream."); }
                PdfStreamRange span = await StreamRangeAsync(read.Stream, offset, token).ConfigureAwait(false);
                await LoadFilterMetadataAsync(read.Stream.Object, token).ConfigureAwait(false);
                ReadOnlyMemory<byte> bytes = await ReadPayloadAsync(span, token).ConfigureAwait(false);
                section = ReadXrefStream(read.Stream.Object with { Stream = bytes }, token);
            }
            ApplySection(section, hybrid);
            PdfValue trailer = section.Trailer;
            if (read.Table.HasValue && trailer.Get("XRefStm").Kind != PdfValueKind.Null)
            { await ReadSectionAsync(trailer.Get("XRefStm").Integer(), token, hybrid: true).ConfigureAwait(false); }
            if (trailer.Get("Prev").Kind != PdfValueKind.Null)
            { await ReadSectionAsync(trailer.Get("Prev").Integer(), token).ConfigureAwait(false); }
            return trailer;
        }

        internal async ValueTask<PdfValue> ResolveAsync(PdfValue value, CancellationToken token)
        {
            int depth = 0;
            HashSet<int>? visited = null;
            while (value.Kind == PdfValueKind.Reference)
            {
                if (++depth > Budget.Options.MaximumDepth) { throw new InvalidDataException("PDF reference chain exceeds the configured depth."); }
                PdfValue target = (await LoadObjectAsync(value, token).ConfigureAwait(false)).Value;
                if (target.Kind == PdfValueKind.Reference && !(visited ??= []).Add(value.ObjectNumber))
                { throw new InvalidDataException("Cyclic PDF reference."); }
                value = target;
            }
            return value;
        }

        internal async ValueTask<PdfObject> LoadObjectAsync(PdfValue reference, CancellationToken token)
        {
            PdfXrefEntry entry = Locate(reference, token);
            int number = reference.ObjectNumber;
            if (_objects.TryGetValue(number, out PdfObject? cached)) { return cached; }
            BeginObject(number);
            try
            {
                PdfObject result;
                if (entry.Kind == 1)
                {
                    PdfIndirectHeader header = await Range.ReadSyntaxAsync(entry.Offset, syntax => ReadIndirectHeader(syntax, reference, token), token,
                        SyntaxEnd(entry.Offset)).ConfigureAwait(false);
                    result = header.Object;
                    if (result.HasStream) { _ranges.Add(result, await StreamRangeAsync(header, entry.Offset, token).ConfigureAwait(false)); }
                }
                else if (entry.Kind == 2)
                {
                    PdfObject container = await LoadObjectAsync(new(PdfValueKind.Reference) { ObjectNumber = entry.Offset }, token).ConfigureAwait(false);
                    await ReadDecodedAsync(container, token).ConfigureAwait(false);
                    result = ReadCompressed(container, number, entry.GenerationOrIndex, token);
                }
                else { throw new InvalidDataException("Unknown PDF object entry."); }
                _objects.Add(number, result);
                return result;
            }
            finally { _active.Remove(number); }
        }

        internal async ValueTask<ReadOnlyMemory<byte>> ReadDecodedAsync(PdfObject obj, CancellationToken token, bool image = false)
        {
            if (_streams.TryGetValue(obj, out ReadOnlyMemory<byte> decoded)) { return decoded; }
            if (!_ranges.TryGetValue(obj, out PdfStreamRange span)) { return Decode(obj, token, image); }
            await LoadFilterMetadataAsync(obj, token).ConfigureAwait(false);
            if (_encryption is null && span.Length > Budget.RemainingDecodedBytes &&
                (await ResolveAsync(obj.Value.Get("Filter"), token).ConfigureAwait(false)).Kind == PdfValueKind.Null)
            { throw new InvalidDataException("PDF decoded streams exceed their byte limit."); }
            ReadOnlyMemory<byte> data = await ReadPayloadAsync(span, token).ConfigureAwait(false);
            return DecodeStream(obj, data, token, image);
        }

        private async ValueTask<PdfStreamRange> StreamRangeAsync(PdfIndirectHeader header, int offset, CancellationToken token)
        {
            int size = (await ResolveAsync(header.Object.Value.Get("Length"), token).ConfigureAwait(false)).Integer();
            int start = checked(offset + header.PayloadPosition);
            Range.CheckRange(start, size);
            return new(start, size);
        }

        private async ValueTask<ReadOnlyMemory<byte>> ReadPayloadAsync(PdfStreamRange span, CancellationToken token)
        {
            int suffix = span.Offset + span.Length;
            await Range.ReadSyntaxAsync(suffix, EndStream, token, SyntaxEnd(suffix)).ConfigureAwait(false);
            return await Range.ReadAsync(span.Offset, span.Length, token).ConfigureAwait(false);
        }

        private int SyntaxEnd(int offset)
        {
            int index = Array.BinarySearch(_syntaxOffsets, offset);
            index = index >= 0 ? index + 1 : ~index;
            return index < _syntaxOffsets.Length ? _syntaxOffsets[index] : Range.Length;
        }

        private async ValueTask LoadFilterMetadataAsync(PdfObject obj, CancellationToken token)
        {
            await LoadListAsync(obj.Value.Get("Filter")).ConfigureAwait(false);
            await LoadListAsync(obj.Value.Get("DecodeParms")).ConfigureAwait(false);

            async ValueTask LoadListAsync(PdfValue entry)
            {
                PdfValue value = await ResolveAsync(entry, token).ConfigureAwait(false);
                if (value.Kind != PdfValueKind.Array) { return; }
                foreach (PdfValue item in value.Items) { await ResolveAsync(item, token).ConfigureAwait(false); }
            }
        }
    }
}

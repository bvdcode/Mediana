// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;

namespace Mediana.Documents.Pdf
{
    internal partial class PdfStorage
    {
        private readonly ReadOnlyMemory<byte> _data;
        private readonly Dictionary<int, PdfXrefEntry> _xref = [];
        private readonly Dictionary<int, PdfObject> _objects = [];
        private readonly Dictionary<PdfObject, ReadOnlyMemory<byte>> _streams = [];
        private readonly HashSet<int> _active = [];
        private readonly HashSet<int> _sections = [];
        private PdfStandardEncryption? _encryption;
        internal PdfBudget Budget { get; }
        internal PdfValue Trailer { get; private set; } = PdfValue.Null;
        internal PdfStorage(ReadOnlyMemory<byte> data, PdfReaderOptions options, CancellationToken token)
        {
            _data = data;
            Budget = new(options);
            if (!data.Span.StartsWith("%PDF-"u8)) { throw new InvalidDataException("Missing PDF header."); }
            int marker = data.Span.LastIndexOf("startxref"u8);
            if (marker < 0) { throw new InvalidDataException("Missing PDF cross-reference offset."); }
            PdfSyntax end = Syntax(marker + 9, token);
            int offset = end.Read().Integer();
            Trailer = ReadSection(offset, token);
            if (Trailer.Get("Encrypt").Kind != PdfValueKind.Null)
            {
                _encryption = PdfStandardEncryption.Open(Resolve(Trailer.Get("Encrypt"), token), Resolve(Trailer.Get("ID"), token), token);
            }
        }
        private PdfSyntax Syntax(int position, CancellationToken token)
        {
            if ((uint)position >= _data.Length) { throw new InvalidDataException("PDF object offset is outside the input."); }
            return new(_data, Budget, token) { Position = position };
        }
        private PdfValue ReadSection(int offset, CancellationToken token, bool hybrid = false)
        {
            BeginSection(offset);
            PdfSyntax syntax = Syntax(offset, token);
            int start = syntax.Position;
            PdfCrossReferenceSection section;
            bool table = syntax.Word() == "xref";
            if (table) { section = ReadTable(syntax, token); }
            else
            {
                syntax.Position = start;
                section = ReadXrefStream(ReadIndirect(syntax, null, token), token);
            }
            ApplySection(section, hybrid);
            PdfValue trailer = section.Trailer;
            if (table && trailer.Get("XRefStm").Kind != PdfValueKind.Null) { ReadSection(trailer.Get("XRefStm").Integer(), token, hybrid: true); }
            if (trailer.Get("Prev").Kind != PdfValueKind.Null) { ReadSection(trailer.Get("Prev").Integer(), token); }
            return trailer;
        }

        private void BeginSection(int offset)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            if (_sections.Count >= Budget.Options.MaximumDepth || !_sections.Add(offset))
            { throw new InvalidDataException("Cyclic or excessive PDF cross-reference history."); }
        }

        private PdfCrossReferenceSection ReadTable(PdfSyntax syntax, CancellationToken token)
        {
            Dictionary<int, PdfXrefEntry> local = [];
            while (true)
            {
                string word = syntax.Word();
                if (word == "trailer") { break; }
                int first = ParseInteger(word), count = ParseInteger(syntax.Word());
                CheckRange(first, count);
                for (int i = 0; i < count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    int position = ParseInteger(syntax.Word()), gen = ParseInteger(syntax.Word());
                    string state = syntax.Word();
                    if (gen > 65535 || state is not ("n" or "f")) { throw new InvalidDataException("Invalid PDF cross-reference entry."); }
                    if (!local.TryAdd(first + i, new(state == "n" ? 1 : 0, position, gen)))
                    { throw new InvalidDataException("Overlapping PDF cross-reference subsections."); }
                }
            }
            return new(syntax.Read(), local);
        }

        private PdfCrossReferenceSection ReadXrefStream(PdfObject stream, CancellationToken token)
        {
            PdfValue trailer = stream.Value;
            if (trailer.Get("Type").Name() != "XRef") { throw new InvalidDataException("Expected a PDF cross-reference stream."); }
            ReadOnlyMemory<byte> entries = Decode(stream, token);
            PdfValue[] widths = trailer.Get("W").Items;
            if (widths.Length != 3) { throw new InvalidDataException("Invalid PDF cross-reference widths."); }
            int[] sizes = widths.Select(x => x.Integer()).ToArray();
            if (sizes.Any(x => x < 0 || x > 8)) { throw new InvalidDataException("Invalid PDF cross-reference field size."); }
            PdfValue ranges = trailer.Get("Index");
            int[] index = ranges.Kind == PdfValueKind.Null ? [0, trailer.Get("Size").Integer()] : ranges.Items.Select(x => x.Integer()).ToArray();
            if (index.Length % 2 != 0) { throw new InvalidDataException("Invalid PDF cross-reference index."); }
            Dictionary<int, PdfXrefEntry> local = [];
            int cursor = 0;
            for (int pair = 0; pair < index.Length; pair += 2)
            {
                int first = index[pair], count = index[pair + 1]; CheckRange(first, count);
                for (int i = 0; i < count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    int kind = sizes[0] == 0 ? 1 : Field(entries.Span, ref cursor, sizes[0]);
                    int field = Field(entries.Span, ref cursor, sizes[1]), last = Field(entries.Span, ref cursor, sizes[2]);
                    if (kind is < 0 or > 2) { throw new NotSupportedException("Unknown PDF cross-reference entry type."); }
                    if (!local.TryAdd(first + i, new(kind, field, last))) { throw new InvalidDataException("Overlapping PDF cross-reference stream ranges."); }
                }
            }
            if (cursor != entries.Length) { throw new InvalidDataException("Cross-reference stream length mismatch."); }
            return new(trailer, local);
        }

        private void ApplySection(PdfCrossReferenceSection section, bool hybrid)
        {
            if (section.Trailer.Kind != PdfValueKind.Dictionary) { throw new InvalidDataException("Invalid PDF trailer."); }
            foreach ((int number, PdfXrefEntry entry) in section.Entries)
            {
                if (!_xref.TryGetValue(number, out PdfXrefEntry prior) || hybrid && prior.Kind == 0 && entry.Kind == 2)
                { _xref[number] = entry; }
            }
        }
        private void CheckRange(int first, int count)
        { if (first < 0 || count < 0 || (long)first + count > Budget.Options.MaximumObjects) { throw new InvalidDataException("PDF object range exceeds its limit."); } }
        private static int ParseInteger(string text)
        { if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value)) { throw new InvalidDataException("Invalid PDF offset or count."); } return value; }
        private static int Field(ReadOnlySpan<byte> data, ref int position, int width)
        {
            if (position > data.Length - width) { throw new InvalidDataException("Truncated cross-reference stream."); }
            ulong value = 0;
            for (int i = 0; i < width; i++) { value = (value << 8) | data[position++]; }
            if (value > int.MaxValue) { throw new InvalidDataException("PDF cross-reference field is too large."); }
            return (int)value;
        }
        internal PdfValue Resolve(PdfValue value, CancellationToken token)
        {
            int depth = 0;
            HashSet<int>? visited = null;
            while (value.Kind == PdfValueKind.Reference)
            {
                if (++depth > Budget.Options.MaximumDepth)
                {
                    throw new InvalidDataException("PDF reference chain exceeds the configured depth.");
                }
                PdfValue target = Object(value, token).Value;
                if (target.Kind == PdfValueKind.Reference && !(visited ??= []).Add(value.ObjectNumber))
                {
                    throw new InvalidDataException("Cyclic PDF reference.");
                }
                value = target;
            }
            return value;
        }
        private PdfXrefEntry Locate(PdfValue reference, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (reference.Kind != PdfValueKind.Reference) { throw new InvalidDataException("Expected an indirect PDF object."); }
            if (!_xref.TryGetValue(reference.ObjectNumber, out PdfXrefEntry entry) || entry.Kind == 0 || reference.Generation != (entry.Kind == 2 ? 0 : entry.GenerationOrIndex))
            { throw new InvalidDataException("Missing or invalid PDF object reference."); }
            return entry;
        }

        private void BeginObject(int number)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            if (_active.Count >= Budget.Options.MaximumDepth || !_active.Add(number)) { throw new InvalidDataException("Cyclic PDF object dependency."); }
        }

        internal PdfObject Object(PdfValue reference, CancellationToken token)
        {
            PdfXrefEntry entry = Locate(reference, token);
            int number = reference.ObjectNumber;
            if (_objects.TryGetValue(number, out PdfObject? cached)) { return cached; }
            if (_range is not null) { throw new InvalidOperationException("The PDF object must be loaded asynchronously before interpretation."); }
            BeginObject(number);
            try
            {
                PdfObject result = entry.Kind switch
                {
                    1 => ReadIndirect(Syntax(entry.Offset, token), reference, token),
                    2 => ReadCompressed(Object(new(PdfValueKind.Reference) { ObjectNumber = entry.Offset }, token), number, entry.GenerationOrIndex, token),
                    _ => throw new InvalidDataException("Unknown PDF object entry.")
                };
                _objects.Add(number, result);
                return result;
            }
            finally { _active.Remove(number); }
        }

        private PdfObject ReadCompressed(PdfObject container, int number, int entryIndex, CancellationToken token)
        {
            if (container.Value.Get("Type").Name() != "ObjStm") { throw new InvalidDataException("Invalid PDF object stream."); }
            int count = container.Value.Get("N").Integer(), first = container.Value.Get("First").Integer();
            CheckRange(0, count);
            ReadOnlyMemory<byte> data = Decode(container, token);
            if (first < 0 || first > data.Length || entryIndex >= count) { throw new InvalidDataException("Invalid object stream index."); }
            PdfSyntax header = new(data.Slice(0, first), Budget, token);
            int target = -1;
            for (int i = 0; i < count; i++)
            {
                int id = header.Read().Integer(), position = header.Read().Integer();
                if (position < 0 || position >= data.Length - first) { throw new InvalidDataException("Invalid compressed object offset."); }
                if (i == entryIndex)
                { if (id != number) { throw new InvalidDataException("Object stream number mismatch."); } target = position; }
            }
            PdfSyntax body = new(data, Budget, token) { Position = checked(first + target) };
            return new(body.Read(), default);
        }

        private PdfIndirectHeader ReadIndirectHeader(PdfSyntax syntax, PdfValue? expected, CancellationToken token)
        {
            int number = syntax.Read().Integer(), generation = syntax.Read().Integer(); syntax.Expect("obj");
            if (number <= 0 || generation is < 0 or > 65535) { throw new InvalidDataException("Invalid PDF indirect object identity."); }
            if (expected is not null && (number != expected.ObjectNumber || generation != expected.Generation)) { throw new InvalidDataException("PDF indirect object identity mismatch."); }
            PdfValue value = syntax.Read();
            string next = syntax.Word();
            if (next == "endobj")
            {
                if (expected is not null) { _encryption?.DecryptStrings(value, number, generation, token); }
                return new(new(value, default), -1);
            }
            if (next != "stream" || value.Kind != PdfValueKind.Dictionary) { throw new InvalidDataException("Invalid PDF indirect object ending."); }
            int start = syntax.Position, position = start;
            syntax.RequireLookahead();
            if (position < syntax.Data.Length && syntax.Data.Span[position] == 13)
            {
                syntax.Position = ++position;
                syntax.RequireLookahead();
            }
            if (position < syntax.Data.Length && syntax.Data.Span[position] == 10) { position++; }
            else if (position == start)
            { throw new InvalidDataException("Missing PDF stream line ending."); }
            if (expected is not null) { _encryption?.DecryptStrings(value, number, generation, token); }
            return new(new(value, default, true, number, generation), position);
        }

        private PdfObject ReadIndirect(PdfSyntax syntax, PdfValue? expected, CancellationToken token)
        {
            PdfIndirectHeader header = ReadIndirectHeader(syntax, expected, token);
            if (!header.Object.HasStream) { return header.Object; }
            int length = Resolve(header.Object.Value.Get("Length"), token).Integer();
            if (length < 0 || header.PayloadPosition > syntax.Data.Length - length) { throw new InvalidDataException("PDF stream length exceeds the input."); }
            ReadOnlyMemory<byte> stream = syntax.Data.Slice(header.PayloadPosition, length);
            syntax.Position = header.PayloadPosition + length;
            EndStream(syntax);
            return header.Object with { Stream = stream };
        }

        private static bool EndStream(PdfSyntax syntax)
        {
            syntax.Expect("endstream"); syntax.Expect("endobj");
            return true;
        }
        /// <summary>Returns read-only stream data retained by this storage. Consumers must not modify its backing memory.</summary>
        internal ReadOnlyMemory<byte> Decode(PdfObject obj, CancellationToken token, bool image = false)
        {
            if (!obj.HasStream) { throw new InvalidDataException("Expected a PDF stream."); }
            if (_streams.TryGetValue(obj, out ReadOnlyMemory<byte> prior)) { return prior; }
            if (_ranges.ContainsKey(obj)) { throw new InvalidOperationException("The PDF stream must be loaded asynchronously before decoding."); }
            return DecodeStream(obj, obj.Stream, token, image);
        }

        private ReadOnlyMemory<byte> DecodeStream(PdfObject obj, ReadOnlyMemory<byte> encoded, CancellationToken token, bool image)
        {
            PdfValue filters = Resolve(obj.Value.Get("Filter"), token), parameters = Resolve(obj.Value.Get("DecodeParms"), token);
            PdfValue[] list = filters.Kind == PdfValueKind.Null ? [] : filters.Kind == PdfValueKind.Array ? filters.Items : [filters];
            if (parameters.Kind == PdfValueKind.Array && parameters.Items.Length != list.Length) { throw new InvalidDataException("PDF filter parameters do not match the filter chain."); }
            bool encrypted = _encryption is not null && obj.Number != 0 && obj.Value.Get("Type").Text != "XRef";
            bool crypt = list.Length > 0 && Resolve(list[0], token).Text == "Crypt";
            PdfValue cryptParameters = crypt ? Resolve(parameters.Kind == PdfValueKind.Array ? parameters.Items[0] : parameters, token) : PdfValue.Null;
            if (crypt && (!encrypted || cryptParameters.Kind is not (PdfValueKind.Dictionary or PdfValueKind.Null)))
            { throw new InvalidDataException("Invalid PDF Crypt stream filter."); }
            if (crypt && cryptParameters.Kind == PdfValueKind.Null) { cryptParameters = new(PdfValueKind.Dictionary); }
            ReadOnlyMemory<byte> data = encrypted ? _encryption!.DecryptStream(obj with { Stream = encoded }, cryptParameters, token) : encoded;
            for (int i = crypt ? 1 : 0; i < list.Length; i++)
            {
                string filter = Resolve(list[i], token).Name();
                if (image && filter is "JPXDecode" or "JBIG2Decode" or "DCTDecode")
                { if (i != list.Length - 1) { throw new NotSupportedException("Image codecs must end the PDF filter chain."); } break; }
                PdfValue parameter = parameters.Kind == PdfValueKind.Array ? parameters.Items[i] : parameters;
                parameter = Resolve(parameter, token);
                if (image && filter is "CCITTFaxDecode" or "CCF")
                {
                    if (i != list.Length - 1) { throw new NotSupportedException("An image CCITT filter must end the PDF filter chain."); }
                    data = PdfCcittImage.Decode(data, obj.Value, parameter, this, token);
                }
                else
                {
                    int limit = i == list.Length - 1 ? Budget.RemainingDecodedBytes : Budget.Options.MaximumDecodedBytes;
                    data = PdfFilters.Decode(data, filter, parameter, limit, token);
                }
            }
            Budget.Decoded(data.Length);
            _streams.Add(obj, data);
            return data;
        }
    }
}

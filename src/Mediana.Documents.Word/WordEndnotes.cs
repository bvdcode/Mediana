// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Xml.Linq;

namespace Mediana.Documents.Word
{
    internal class WordEndnotes(WordReadContext context, string main, XElement? documentProperties)
    {
        private readonly Dictionary<int, string> _labels = [];
        private readonly List<XElement> _sectionEnd = [];
        private readonly List<XElement> _documentEnd = [];
        private Dictionary<int, XElement>? _notes;
        private XElement? _section;
        private string? _part;
        private int? _nextNumber;

        internal void BeginSection(XElement properties)
        {
            _section = properties;
            if (Property("numRestart") == "eachSect") { _nextNumber = null; }
        }

        internal string Reference(XElement reference, string part)
        {
            if (part != main) { throw new InvalidDataException("A Word endnote reference must be in the main document."); }
            int id = Id(reference);
            if (_labels.TryGetValue(id, out string? existing)) { return existing; }
            _notes ??= ReadDefinitions();
            if (!_notes.TryGetValue(id, out XElement? note))
            { throw new InvalidDataException($"Missing Word endnote with ID {id}."); }

            string? custom = context.Attribute(reference, "customMarkFollows");
            if (custom is not (null or "false" or "0" or "off"))
            { throw new NotSupportedException("Custom Word endnote marks are not supported."); }
            if (Property("numRestart") is not (null or "continuous" or "eachSect"))
            { throw new NotSupportedException("Unsupported Word endnote numbering restart."); }
            int number = _nextNumber ?? WordReadContext.Integer(Property("numStart") ?? "1");
            if (number < 0) { throw new InvalidDataException("Invalid Word endnote start number."); }
            string label = WordNumbering.Format(number, Property("numFmt") ?? "lowerRoman");
            _labels.Add(id, label);
            _nextNumber = checked(number + 1);
            switch (Property("pos"))
            {
                case "sectEnd": _sectionEnd.Add(note); break;
                case null or "docEnd": _documentEnd.Add(note); break;
                default: throw new InvalidDataException("Invalid Word endnote placement.");
            }
            return label;
        }

        internal string? Mark(XElement marker, string part)
        {
            if (part != _part) { return null; }
            XElement? note = marker.Ancestors(context.W + "endnote").FirstOrDefault();
            return note is null ? null : _labels[Id(note)];
        }

        internal IReadOnlyList<WordBlock> ReadSectionEnd(WordContentReader reader, bool last)
        {
            if (!last && WordReadContext.On(_section?.Element(context.W + "suppressEndnotes"))) { return []; }
            if (last) { _sectionEnd.AddRange(_documentEnd); }
            if (_sectionEnd.Count == 0) { return []; }
            List<WordBlock> result = [];
            foreach (XElement note in _sectionEnd) { result.AddRange(reader.Blocks(note, _part!)); }
            _sectionEnd.Clear();
            return result.AsReadOnly();
        }

        private Dictionary<int, XElement> ReadDefinitions()
        {
            _part = context.RelatedPart(main, "endnotes") ?? throw new InvalidDataException("Word endnotes relationship is missing.");
            XElement root = context.Xml(_part);
            if (root.Name != context.W + "endnotes") { throw new InvalidDataException("Invalid Word endnotes part."); }
            Dictionary<int, XElement> notes = [];
            foreach (XElement note in root.Elements(context.W + "endnote"))
            {
                context.Token.ThrowIfCancellationRequested();
                if (context.Attribute(note, "type") is not (null or "normal")) { continue; }
                if (!notes.TryAdd(Id(note), note)) { throw new InvalidDataException("Duplicate Word endnote ID."); }
            }
            return notes;
        }

        private int Id(XElement element) => WordReadContext.Integer(context.Attribute(element, "id") ??
            throw new InvalidDataException("Word endnote ID is missing."));

        private string? Property(string name) =>
            context.Value(_section?.Element(context.W + "endnotePr")?.Element(context.W + name))
            ?? context.Value(documentProperties?.Element(context.W + name));
    }
}

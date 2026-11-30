// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Xml.Linq;

namespace Mediana.Documents.Word
{
    internal class WordFootnotes(WordReadContext context, string main, XElement? defaults)
    {
        private readonly Dictionary<int, WordFootnote> _references = [];
        private Dictionary<int, XElement>? _definitions;
        private XElement? _section;
        private string? _part;
        private int? _next;

        internal void BeginSection(XElement section)
        {
            _section = section.Element(context.W + "footnotePr");
            if (Property("numRestart") == "eachSect") { _next = null; }
        }

        internal WordFootnote Reference(XElement reference, string part, WordContentReader reader)
        {
            if (part != main) { throw new InvalidDataException("A Word footnote reference must be in the main document."); }
            int id = Id(reference);
            if (_references.TryGetValue(id, out WordFootnote? existing)) { return existing; }
            if (context.Attribute(reference, "customMarkFollows") is not (null or "false" or "0" or "off"))
            { throw new NotSupportedException("Custom Word footnote marks are not supported."); }
            if (Property("numRestart") is not (null or "continuous" or "eachSect"))
            { throw new NotSupportedException("Only continuous or per-section Word footnote numbering is supported."); }
            bool beneathText = Property("pos") switch
            {
                null or "pageBottom" => false,
                "beneathText" => true,
                _ => throw new NotSupportedException("Unsupported Word footnote placement.")
            };
            int number = _next ?? WordReadContext.Integer(Property("numStart") ?? "1");
            if (number < 0) { throw new InvalidDataException("Invalid Word footnote start number."); }
            _definitions ??= ReadDefinitions();
            if (!_definitions.TryGetValue(id, out XElement? definition))
            { throw new InvalidDataException($"Missing Word footnote with ID {id}."); }
            WordFootnote note = new(id, WordNumbering.Format(number, Property("numFmt") ?? "decimal"), beneathText);
            _references.Add(id, note);
            _next = checked(number + 1);
            note.Blocks = reader.Blocks(definition, _part!);
            return note;
        }

        internal string? Mark(XElement marker, string part) =>
            part == _part && marker.Ancestors(context.W + "footnote").FirstOrDefault() is XElement note
                ? _references[Id(note)].Label : null;

        private Dictionary<int, XElement> ReadDefinitions()
        {
            _part = context.RelatedPart(main, "footnotes") ?? throw new InvalidDataException("Word footnotes relationship is missing.");
            XElement root = context.Xml(_part);
            if (root.Name != context.W + "footnotes") { throw new InvalidDataException("Invalid Word footnotes part."); }
            Dictionary<int, XElement> notes = [];
            foreach (XElement note in root.Elements(context.W + "footnote"))
            {
                context.Token.ThrowIfCancellationRequested();
                if (context.Attribute(note, "type") is not (null or "normal")) { continue; }
                if (!notes.TryAdd(Id(note), note)) { throw new InvalidDataException("Duplicate Word footnote ID."); }
            }
            return notes;
        }

        private int Id(XElement element) => WordReadContext.Integer(context.Attribute(element, "id")
            ?? throw new InvalidDataException("Word footnote ID is missing."));

        private string? Property(string name) =>
            context.Value(_section?.Element(context.W + name)) ?? context.Value(defaults?.Element(context.W + name));
    }
}

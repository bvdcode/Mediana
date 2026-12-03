// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Compound;

namespace Mediana.Documents.Word
{
    /// <summary>Reads Word 97–2003 documents into the shared Word layout model.</summary>
    public static class BinaryWordReader
    {
        public static WordDocument Read(ReadOnlyMemory<byte> input, WordReaderOptions? options = null, CancellationToken cancellationToken = default)
        {
            options ??= new();
            using CompoundFile file = WordCompoundInput.Open(input, options, cancellationToken);
            return Read(file, options, cancellationToken);
        }

        internal static WordDocument Read(CompoundFile file, WordReaderOptions options, CancellationToken cancellationToken)
        {
            BinaryWordData data = new(file, options, cancellationToken);
            BinaryWordText text = new(data, cancellationToken);
            IReadOnlyList<BinaryWordSection> source = BinaryWordSections.Read(data, cancellationToken);
            HashSet<string> warnings = new(StringComparer.Ordinal);
            using BinaryWordPictures pictures = new(file, options, cancellationToken);
            BinaryWordDrawings drawings = new(data, options, warnings, cancellationToken);
            BinaryWordParagraphs paragraphs = new(data, text, pictures, drawings, options, cancellationToken);
            List<WordSection> sections = new(source.Count);
            BinaryWordHeaders headers = new(data, text, source.Count, paragraphs, warning => warnings.Add(warning));
            foreach (BinaryWordSection section in source)
            {
                (WordMarginContent header, WordMarginContent footer) = headers.Next();
                sections.Add(new(paragraphs.Read(section.Start, section.End), section.Geometry, header, footer, section.Break,
                    section.TitlePage, data.FacingPages));
            }
            return new(sections.AsReadOnly(), Array.AsReadOnly(warnings.ToArray()));
        }
    }
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Xml.Linq;

namespace Mediana.Documents.Word
{
    internal partial class WordContentReader
    {
        private static readonly XNamespace MathNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/math";

        private WordMath ReadMath(XElement element, WordRunFormat format, int depth = 0)
        {
            context.Token.ThrowIfCancellationRequested();
            if (depth >= 32) { throw new InvalidDataException("Word equation nesting exceeds its layout limit."); }
            XNamespace m = MathNamespace;
            if (element.Name.Namespace != m) { throw new InvalidDataException("Invalid Word equation element."); }
            switch (element.Name.LocalName)
            {
                case "r":
                    WordRunFormat style = _formats.Run(format, element.Element(W + "rPr"), false);
                    string text = string.Concat(element.Elements(m + "t").Select(t => t.Value));
                    context.CountText(text.Length);
                    return new(WordMathKind.Run, style, text, []);
                case "sSub": return Pair(WordMathKind.Subscript, "e", "sub");
                case "sSup": return Pair(WordMathKind.Superscript, "e", "sup");
                case "f":
                    if ((string?)element.Element(m + "fPr")?.Element(m + "type")?.Attribute(m + "val") is not (null or "bar"))
                    { throw new NotSupportedException("Unsupported Word equation fraction style."); }
                    return Pair(WordMathKind.Fraction, "num", "den");
                case "oMathPara" or "oMath" or "e" or "sub" or "sup" or "num" or "den":
                    return new(WordMathKind.Row, format, string.Empty, element.Elements()
                        .Where(item => item.Name != m + "oMathParaPr" && item.Name != m + "argPr")
                        .Select(item => ReadMath(item, format, depth + 1)).ToArray());
                default: throw new NotSupportedException("Unsupported Word equation element: " + element.Name.LocalName);
            }

            WordMath Pair(WordMathKind kind, string first, string second) =>
                new(kind, format, string.Empty, [Operand(first), Operand(second)]);

            WordMath Operand(string name) => ReadMath(element.Element(m + name)
                ?? throw new InvalidDataException("Missing Word equation operand: " + name), format, depth + 1);
        }
    }
}

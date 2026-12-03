// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Xml.Linq;

namespace Mediana.Documents.Word
{
    internal partial class WordContentReader
    {
        private static readonly XNamespace Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

        private IEnumerable<XElement> SelectContent(IEnumerable<XElement> elements)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            foreach (XElement item in elements)
            {
                context.Token.ThrowIfCancellationRequested();
                if (item.Name != Compatibility + "AlternateContent") { yield return item; continue; }
                XElement? selected = null;
                foreach (XElement choice in item.Elements(Compatibility + "Choice"))
                {
                    string[] prefixes = ((string?)choice.Attribute("Requires") ?? string.Empty)
                        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (prefixes.Length == 0) { throw new InvalidDataException("Word compatibility choice has no required namespace."); }
                    bool supported = true;
                    foreach (string prefix in prefixes)
                    {
                        XNamespace ns = choice.GetNamespaceOfPrefix(prefix)
                            ?? throw new InvalidDataException("Word compatibility choice refers to an undeclared prefix.");
                        if (ns != WordShapeNamespace && ns != W && ns != MathNamespace) { supported = false; }
                    }
                    if (supported) { selected = choice; break; }
                }
                selected ??= item.Element(Compatibility + "Fallback");
                if (selected is null) { continue; }
                foreach (XElement child in SelectContent(selected.Elements())) { yield return child; }
            }
        }
    }
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Mediana.Images.Svg
{
    internal partial class SvgCssSelector(string[] types, (char Kind, string Name, string? Value)[][] compounds,
        (int Ids, int Attributes, int Types) specificity)
    {
        internal (int Ids, int Attributes, int Types) Specificity { get; } = specificity;

        [GeneratedRegex("""\G(?:([#.])([-_a-zA-Z][-_a-zA-Z0-9]*)|\[\s*([_a-zA-Z][-_a-zA-Z0-9]*)\s*(?:=\s*(?:"([^"\\\r\n]*)"|'([^'\\\r\n]*)'|([-_a-zA-Z][-_a-zA-Z0-9]*))\s*)?\]|([-_a-zA-Z][-_a-zA-Z0-9]*|\*))""", RegexOptions.CultureInvariant)]
        private static partial Regex Token();

        internal static SvgCssSelector? Parse(string selector)
        {
            List<string> types = [];
            List<(char Kind, string Name, string? Value)[]> compounds = [];
            int ids = 0, attributes = 0, elements = 0;
            int position = 0;
            while (position < selector.Length)
            {
                string type = "*";
                List<(char Kind, string Name, string? Value)> conditions = [];
                bool found = false;
                for (Match match = Token().Match(selector, position); match.Success; match = match.NextMatch())
                {
                    GroupCollection groups = match.Groups;
                    if (groups[7].Success)
                    {
                        if (found) { return null; }
                        type = groups[7].Value;
                        if (type != "*") { elements++; }
                    }
                    else if (groups[3].Success)
                    {
                        Group value = groups[4].Success ? groups[4] : groups[5].Success ? groups[5] : groups[6];
                        conditions.Add(('[', groups[3].Value, value.Success ? value.Value : null));
                        attributes++;
                    }
                    else
                    {
                        char kind = groups[1].ValueSpan[0];
                        conditions.Add((kind, groups[2].Value, null));
                        if (kind == '#') { ids++; }
                        else { attributes++; }
                    }
                    found = true;
                    position += match.Length;
                }

                if (!found) { return null; }
                types.Add(type);
                compounds.Add(conditions.ToArray());
                while (position < selector.Length && char.IsWhiteSpace(selector[position])) { position++; }
                if (position == selector.Length)
                { return new(types.ToArray(), compounds.ToArray(), (ids, attributes, elements)); }
                if (selector[position++] != '>') { return null; }
                while (position < selector.Length && char.IsWhiteSpace(selector[position])) { position++; }
            }

            return null;
        }

        internal bool Matches(XElement element)
        {
            for (int i = compounds.Length - 1; i >= 0; i--)
            {
                if (types[i] != "*" && types[i] != element.Name.LocalName) { return false; }
                foreach ((char kind, string name, string? value) in compounds[i])
                {
                    bool matches = kind switch
                    {
                        '#' => (string?)element.Attribute("id") == name,
                        '.' => HasClass((string?)element.Attribute("class"), name),
                        '[' => element.Attribute(name) is XAttribute attribute && (value is null || attribute.Value == value),
                        _ => throw new InvalidOperationException("Invalid parsed SVG CSS selector.")
                    };
                    if (!matches) { return false; }
                }
                if (i != 0)
                {
                    if (element.Parent is not XElement parent) { return false; }
                    element = parent;
                }
            }
            return true;
        }

        private static bool HasClass(string? classes, string name)
        {
            foreach (Range word in classes.AsSpan().SplitAny(" \t\r\n\f".AsSpan()))
            {
                if (classes.AsSpan()[word].SequenceEqual(name)) { return true; }
            }
            return false;
        }

        internal static IEnumerable<string> SplitList(string text)
        {
            int start = 0;
            char quote = '\0';
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quote != '\0')
                {
                    if (c == quote) { quote = '\0'; }
                }
                else if (c is '"' or '\'')
                {
                    quote = c;
                }
                else if (c == ',')
                {
                    yield return text[start..i].Trim();
                    start = i + 1;
                }
            }
            yield return text[start..].Trim();
        }
    }
}

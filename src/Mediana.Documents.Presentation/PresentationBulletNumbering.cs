// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Mediana.Documents.Presentation
{
    internal class PresentationBulletNumbering
    {
        private readonly (string? Scheme, int Number)[] _levels = new (string?, int)[9];

        internal string? Read(XElement? bullet, int level, XElement? directProperties)
        {
            Array.Clear(_levels, level + 1, _levels.Length - level - 1);
            if (bullet?.Name.LocalName != "buAutoNum")
            {
                _levels[level] = default;
                return bullet?.Name.LocalName == "buChar" && bullet is not null
                    ? (string?)bullet.Attribute("char") ?? throw new InvalidDataException("Missing presentation bullet character.")
                    : null;
            }
            string scheme = (string?)bullet.Attribute("type") ?? throw new InvalidDataException("Missing presentation numbering scheme.");
            XAttribute? explicitStart = bullet.Attribute("startAt");
            int start = 1;
            if (explicitStart is not null && (!int.TryParse(explicitStart.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out start)
                || start is < 1 or > 32767))
            { throw new InvalidDataException("Invalid presentation bullet start number."); }
            int value = _levels[level].Scheme == scheme && !(explicitStart is not null && bullet.Parent == directProperties)
                ? checked(_levels[level].Number + 1) : start;
            _levels[level] = (scheme, value);
            return Format(scheme, value);
        }

        private static string Format(string scheme, int value) => scheme switch
        {
            "arabicPlain" => Digits(value),
            "arabicPeriod" => Digits(value) + ".",
            "arabicParenR" => Digits(value) + ")",
            "arabicParenBoth" => "(" + Digits(value) + ")",
            "alphaLcPeriod" => Letters(value, 'a') + ".",
            "alphaUcPeriod" => Letters(value, 'A') + ".",
            "alphaLcParenR" => Letters(value, 'a') + ")",
            "alphaUcParenR" => Letters(value, 'A') + ")",
            "alphaLcParenBoth" => "(" + Letters(value, 'a') + ")",
            "alphaUcParenBoth" => "(" + Letters(value, 'A') + ")",
            "romanLcPeriod" => Roman(value).ToLowerInvariant() + ".",
            "romanUcPeriod" => Roman(value) + ".",
            "romanLcParenR" => Roman(value).ToLowerInvariant() + ")",
            "romanUcParenR" => Roman(value) + ")",
            "romanLcParenBoth" => "(" + Roman(value).ToLowerInvariant() + ")",
            "romanUcParenBoth" => "(" + Roman(value) + ")",
            _ => throw new NotSupportedException("Unsupported presentation bullet numbering scheme: " + scheme)
        };

        private static string Digits(int value) => value.ToString(CultureInfo.InvariantCulture);
        private static string Letters(int value, char first) => new((char)(first + (value - 1) % 26), (value - 1) / 26 + 1);

        private static string Roman(int value)
        {
            if (value > 3999) { throw new NotSupportedException("Presentation Roman numbering exceeds 3999."); }
            ReadOnlySpan<int> values = [1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1];
            ReadOnlySpan<string> symbols = ["M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I"];
            StringBuilder result = new();
            for (int i = 0; i < values.Length; i++)
            {
                while (value >= values[i]) { result.Append(symbols[i]); value -= values[i]; }
            }
            return result.ToString();
        }
    }
}

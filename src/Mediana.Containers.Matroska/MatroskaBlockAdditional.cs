// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;

namespace Mediana.Containers.Matroska
{
    /// <summary>Identifies native BlockAdditional payloads carried as media packet side data.</summary>
    public static class MatroskaBlockAdditional
    {
        private const string Prefix = "matroska.block-additional.";

        /// <summary>Gets the packet side-data kind for a positive BlockAddID.</summary>
        public static string GetKind(ulong id)
        {
            ArgumentOutOfRangeException.ThrowIfZero(id);
            return Prefix + id.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Recognizes a Matroska side-data kind and returns its native BlockAddID.</summary>
        public static bool TryGetId(string kind, out ulong id)
        {
            ArgumentNullException.ThrowIfNull(kind);
            ReadOnlySpan<char> text = kind;
            if (text.StartsWith(Prefix, StringComparison.Ordinal))
            {
                ReadOnlySpan<char> value = text[Prefix.Length..];
                if (!value.IsEmpty && value[0] != '0' &&
                    ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id))
                {
                    return true;
                }
            }
            id = 0;
            return false;
        }
    }
}

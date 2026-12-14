// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Audio
{
    public enum G722Packing
    {
        /// <summary>One code per octet, with unused auxiliary bits at the least significant end.</summary>
        OctetAligned,
        /// <summary>One code per octet, with the code in the least significant bits.</summary>
        RightAligned,
        /// <summary>Consecutive codes packed least significant bit first within each payload.</summary>
        Packed
    }
}

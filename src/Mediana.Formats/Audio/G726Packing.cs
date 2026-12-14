// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Audio
{
    /// <summary>Order of G.726 code bits within each payload.</summary>
    public enum G726Packing
    {
        /// <summary>G726-* RTP payloads as specified in RFC 3551.</summary>
        LeastSignificantFirst,
        /// <summary>AAL2-G726-* RTP payloads and G.726 WAVE.</summary>
        MostSignificantFirst
    }
}

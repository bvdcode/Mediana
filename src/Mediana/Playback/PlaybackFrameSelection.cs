// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    public enum PlaybackFrameSelection
    {
        /// <summary>First presentation starting at or after the requested position.</summary>
        AtOrAfter,
        /// <summary>First visible picture from the last codec-validated restart at or before the requested position.</summary>
        PreviousRandomAccess
    }
}

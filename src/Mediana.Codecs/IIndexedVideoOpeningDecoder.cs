// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs
{
    /// <summary>Allows early output of a complete, independently decoded opening picture.
    /// Called only after the first accepted packet following open or reset.</summary>
    internal interface IIndexedVideoOpeningDecoder
    {
        /// <summary>Number of following packets that could affect the first output, or zero if ineligible.</summary>
        int OpeningLookaheadPackets { get; }

        /// <summary>The entire reorder window contains only later, non-sync pictures.</summary>
        void ReleaseOpeningFrame();
    }
}

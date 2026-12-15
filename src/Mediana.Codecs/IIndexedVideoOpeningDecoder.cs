// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs
{
    /// <summary>Describes which opening picture decisions can use indexed packet timing.</summary>
    internal interface IIndexedVideoOpeningDecoder
    {
        /// <summary>Each access unit represents a complete frame with the packet's PTS, without field pairing.</summary>
        bool HasOneFramePerPacket { get; }

        /// <summary>Number of following packets that could affect the first output, or zero if ineligible.
        /// Queried only after the first accepted packet following open or reset.</summary>
        int OpeningLookaheadPackets { get; }

        /// <summary>The entire reorder window contains only later, non-sync pictures.</summary>
        void ReleaseOpeningFrame();
    }
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Codecs
{
    /// <summary>Sequential recovery on the same stream, including in-band configuration changes.</summary>
    internal interface ILiveVideoRestart
    {
        /// <summary>Discard picture references and pending output, retaining the current stream configuration.</summary>
        void ResetPictures();

        /// <summary>Return true to submit this packet. Otherwise retain any configuration it carries and skip the picture.</summary>
        bool PrepareRestart(MediaPacket packet, CancellationToken cancellationToken);
    }
}

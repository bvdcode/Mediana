// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers
{
    /// <summary>Optional edit support on the original packet timeline. Set before writing the first packet.</summary>
    public interface IContainerPresentationWriter
    {
        void SetPresentationOrigin(MediaTimestamp origin);
        void SetPresentationRange(int streamIndex, MediaTimeRange range);
    }
}

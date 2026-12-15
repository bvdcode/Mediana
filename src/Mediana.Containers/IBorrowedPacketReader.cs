// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers
{
    /// <summary>Reads directly from the current input window. A false callback stops before the next packet read.</summary>
    internal interface IBorrowedPacketReader
    {
        ValueTask<bool> VisitPacketsAsync(Func<MediaPacketView, bool> visit, CancellationToken cancellationToken);
    }
}

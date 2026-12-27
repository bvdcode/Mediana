// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Execution
{
    internal enum MediaEncodeSourceState
    {
        Active,
        InputCompleted,
        Ended,
        Faulted,
        Disposed
    }
}

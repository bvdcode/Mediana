// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers
{
    /// <summary>The sparse index cannot serve the requested operation. A packet index may still be usable.</summary>
    public class CueIndexUnavailableException(string message) : NotSupportedException(message)
    {
    }
}

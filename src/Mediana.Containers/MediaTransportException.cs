// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers
{
    /// <summary>Reports a transport failure with the protocol's own retry classification.</summary>
    public class MediaTransportException(string message, bool isTransient, Exception? innerException = null)
        : IOException(message, innerException)
    {
        public bool IsTransient { get; } = isTransient;
    }
}

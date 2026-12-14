// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    public enum LiveConnectionState
    {
        Connecting,
        Playing,
        Reconnecting,
        Ended,
        Failed,
        Stopped
    }
}

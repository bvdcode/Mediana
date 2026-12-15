// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    public enum RtpResendResult
    {
        Unavailable,
        Success,
        RecentlySent,
        BudgetExhausted
    }
}

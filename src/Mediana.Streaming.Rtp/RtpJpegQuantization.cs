// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    internal record RtpJpegQuantization(int Precision, int TableCount, byte[] Tables);
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtsp
{
    internal record RtspMessage(int Status, Dictionary<string, string> Headers, ReadOnlyMemory<byte> Body)
    {
        public string? Get(string name) => Headers.GetValueOrDefault(name);
    }
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;

namespace Mediana.Streaming.Hls
{
    internal class HlsAacPacketBuffer(AacEncoder encoder) : HlsPacketBuffer(encoder.Stream, encoder)
    {
        public AacEncoder Encoder { get; } = encoder;
    }
}

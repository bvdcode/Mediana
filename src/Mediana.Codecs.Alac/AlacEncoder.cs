// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Alac
{
    internal class AlacEncoder(AudioFormat format, AlacConfiguration config, EncodedStreamInfo stream, MediaBufferAllocator allocator)
        : PcmBlockEncoder(format, config.FrameLength, checked((config.ChannelCount + 1) * config.FrameLength * sizeof(int)), stream, allocator)
    {
        protected override int MaximumPacketBytes(int samples) => AlacPacketEncoder.MaximumBytes(config, samples);

        protected override int WritePacket(ReadOnlySpan<byte> pcm, int samples, long firstSample,
            Span<byte> scratch, Span<byte> destination, CancellationToken token) =>
            AlacPacketEncoder.Encode(pcm, samples, config, MemoryMarshal.Cast<byte, int>(scratch), destination, token);
    }
}

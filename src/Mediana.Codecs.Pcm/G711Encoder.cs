// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;

namespace Mediana.Codecs.Pcm
{
    internal class G711Encoder(G711 law, AudioFormat format, int samplesPerPacket, EncodedStreamInfo stream, MediaBufferAllocator allocator)
        : PcmBlockEncoder(format, samplesPerPacket, 0, stream, allocator)
    {
        private readonly int channels = format.Channels.Count;

        protected override int MaximumPacketBytes(int samples) => checked(samples * channels);

        protected override int WritePacket(ReadOnlySpan<byte> pcm, int samples, long firstSample,
            Span<byte> scratch, Span<byte> destination, CancellationToken token)
        {
            law.Encode(MemoryMarshal.Cast<byte, short>(pcm), destination, token);
            return destination.Length;
        }
    }
}

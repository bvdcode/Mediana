// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Flac
{
    internal class FlacEncoder(AudioFormat format, FlacConfiguration configuration, EncodedStreamInfo stream,
        MediaBufferAllocator allocator, bool linearPrediction)
        : PcmBlockEncoder(format, configuration.MaximumBlockSize, FlacPacketEncoder.ScratchBytes(configuration, linearPrediction), stream, allocator)
    {
        private readonly int bytesPerSample = format.BytesPerSample;

        protected override int MaximumPacketBytes(int samples) => FlacPacketEncoder.MaximumBytes(configuration, samples);

        protected override int WritePacket(ReadOnlySpan<byte> pcm, int samples, long firstSample,
            Span<byte> scratch, Span<byte> destination, CancellationToken token) => FlacPacketEncoder.Write(pcm,
                samples, checked((int)(firstSample / configuration.MaximumBlockSize)), bytesPerSample, configuration,
                MemoryMarshal.Cast<byte, long>(scratch), destination, linearPrediction, token);
    }
}

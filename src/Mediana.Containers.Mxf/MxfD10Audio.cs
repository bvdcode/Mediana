// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal static class MxfD10Audio
    {
        internal const int HeaderSize = 4;
        internal const int BytesPerSample = 8 * sizeof(uint);

        internal static async ValueTask ReadAsync(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            PcmSampleBlockFormat pcm, MxfPacket packet, int offset, Memory<byte> destination, CancellationToken token)
        {
            int first = offset / pcm.BlockAlignment;
            int skip = offset % pcm.BlockAlignment;
            int count = (int)(((long)skip + destination.Length + pcm.BlockAlignment - 1) / pcm.BlockAlignment);
            using WritableMediaBuffer input = allocator.Allocate(checked(count * BytesPerSample));
            await source.ReadRequiredAtAsync(packet.Offset + HeaderSize + first * (long)BytesPerSample,
                input.Memory, token).ConfigureAwait(false);
            int sampleBytes = pcm.BitsPerSample / 8;
            int shift = 28 - pcm.BitsPerSample;
            int written = 0;
            for (int i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> row = input.Span.Slice(i * BytesPerSample, BytesPerSample);
                for (int channel = 0; channel < pcm.ChannelCount; channel++)
                {
                    uint sample = BinaryPrimitives.ReadUInt32LittleEndian(row[(channel * 4)..]) >> shift;
                    for (int b = 0; b < sampleBytes; b++)
                    {
                        if (skip > 0) { skip--; continue; }
                        destination.Span[written++] = (byte)(sample >> (8 * b));
                        if (written == destination.Length) { return; }
                    }
                }
            }
        }
    }
}

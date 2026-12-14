// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Tests
{
    internal static class PcmConversionInput
    {
        public static AudioFrame Frame<T>(MediaBufferAllocator allocator, T[] samples, AudioSampleFormat sampleFormat, int channels) where T : unmanaged
        {
            string[] channelNames = Enumerable.Range(0, channels).Select(channel => $"channel-{channel}").ToArray();
            AudioFormat format = new(48000, sampleFormat, AudioStorageLayout.Interleaved, channelNames);
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(samples.AsSpan());
            using WritableMediaBuffer writable = allocator.Allocate(bytes.Length);
            bytes.CopyTo(writable.Memory.Span);
            using MediaBuffer buffer = writable.Publish();
            return new AudioFrame(format, samples.Length / channels, buffer, new MediaTimestamp(-7, new TimeBase(1, 48000)));
        }
    }
}

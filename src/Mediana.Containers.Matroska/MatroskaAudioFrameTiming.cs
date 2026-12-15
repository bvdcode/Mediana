// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Matroska
{
    internal readonly record struct MatroskaAudioFrameTiming(int SampleRate, int Samples, int PrecedingSamples,
        int FrameBytes, ushort HeaderIdentity, bool IsFinalFrameSetInBlock)
    {
        public int DiscardedSamples { get; init; }
        public int PresentedSamples => Samples - Math.Abs(DiscardedSamples);
        public MediaTimestamp PresentationTime { get; init; }
        public bool IsDependent => (HeaderIdentity & 0x8000) == 0 && (HeaderIdentity >> 5 & 3) == 1;

        public MediaPacketSideData? CreatePadding(EncodedStreamFormat format, MediaBufferAllocator allocator) =>
            DiscardedSamples != 0 && format == StreamFormats.Mp3
                ? new AudioPacketPadding(DiscardedSamples).CreateSideData(allocator) : null;

        public static ushort GetIdentity(DtsFrameHeader header) => (ushort)(0x8000 | header.ChannelMode | header.LfeMode << 8);
        public static ushort GetIdentity(Ac3FrameHeader header) => (ushort)(header.BitstreamId |
            header.StreamType << 5 | header.SubstreamId << 7 | header.ChannelMode << 10 | (header.HasLfe ? 1 << 13 : 0));
    }
}

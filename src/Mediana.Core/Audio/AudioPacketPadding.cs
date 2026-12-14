// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;

namespace Mediana.Core.Audio
{
    /// <summary>PCM samples per channel to discard within this packet after decoding.
    /// A positive count trims the end. A negative count trims the beginning, after the packet's timestamp.</summary>
    public readonly record struct AudioPacketPadding(int Samples)
    {
        public const string Kind = "audio.packet-padding";

        public MediaPacketSideData CreateSideData(MediaBufferAllocator allocator)
        {
            using WritableMediaBuffer writable = allocator.Allocate(sizeof(int));
            BinaryPrimitives.WriteInt32LittleEndian(writable.Span, Samples);
            using MediaBuffer buffer = writable.Publish();
            return new(Kind, buffer);
        }

        public static AudioPacketPadding Read(MediaPacketSideDataView data)
        {
            if (data.Kind != Kind || data.Data.Length != sizeof(int))
            {
                throw new InvalidDataException("The audio packet padding side data is invalid.");
            }
            return new(BinaryPrimitives.ReadInt32LittleEndian(data.Data.Span));
        }
    }
}

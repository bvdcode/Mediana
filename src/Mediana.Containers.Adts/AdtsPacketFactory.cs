// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;
using Mediana.Formats;

namespace Mediana.Containers.Adts
{
    internal static class AdtsPacketFactory
    {
        public static EncodedStreamFormat GetFormat(AdtsPacketFraming framing) => framing switch
        {
            AdtsPacketFraming.TransportFrame => StreamFormats.AacAdts,
            AdtsPacketFraming.RawAccessUnit => StreamFormats.Aac,
            _ => throw new ArgumentOutOfRangeException(nameof(framing))
        };

        public static MediaPacket Create(WritableMediaBuffer writable, bool hasCrc, MediaTimestamp timestamp, MediaDuration duration,
            AdtsPacketFraming framing, MediaPacketSideData? metadata)
        {
            if (framing == AdtsPacketFraming.TransportFrame && hasCrc)
            {
                _ = new AdtsFrameLayout(writable.Span);
            }
            if (framing == AdtsPacketFraming.TransportFrame || !hasCrc)
            {
                return new(0, writable, writable.Memory.Length, timestamp, null, timestamp, duration,
                    metadata is null ? null : [metadata]);
            }
            using MediaBuffer buffer = writable.Publish();
            using MediaBuffer payload = buffer.Slice(AdtsPacketProtection.PrefixByteLength,
                buffer.Memory.Length - AdtsPacketProtection.PrefixByteLength);
            using MediaBuffer prefix = buffer.Slice(0, AdtsPacketProtection.PrefixByteLength);
            using MediaPacketSideData protection = new(AdtsPacketProtection.SideDataKind, prefix);
            return new(0, payload, timestamp, timestamp, duration,
                sideData: metadata is null ? [protection] : [protection, metadata]);
        }
    }
}

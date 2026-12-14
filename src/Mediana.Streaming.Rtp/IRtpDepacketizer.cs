// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Converts ordered RTP payloads to the encoded packet representation used by Mediana decoders.</summary>
    public interface IRtpDepacketizer : IDisposable
    {
        EncodedStreamInfo Stream { get; }

        /// <summary>Consumes a borrowed RTP packet. Buffered data must be copied before returning.</summary>
        void Push(RtpPacket packet, MediaTimestamp timestamp, int missingPackets);

        /// <summary>Transfers ownership of an assembled media packet, or returns null when more input is needed.</summary>
        MediaPacket? Read();

        /// <summary>Signals end of input so complete delayed units can be read.</summary>
        void CompleteInput() { }
    }
}

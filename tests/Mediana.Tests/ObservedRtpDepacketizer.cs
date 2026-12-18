// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    internal class ObservedRtpDepacketizer(IRtpDepacketizer inner, Action<int>? onDispose = null) : IRtpDepacketizer
    {
        public EncodedStreamInfo Stream => inner.Stream;
        public int MissingPackets { get; private set; }

        public void Push(RtpPacket packet, MediaTimestamp timestamp, int missingPackets)
        {
            MissingPackets = missingPackets;
            inner.Push(packet, timestamp, missingPackets);
        }

        public MediaPacket? Read() => inner.Read();
        public void CompleteInput() => inner.CompleteInput();

        public void Dispose()
        {
            inner.Dispose();
            onDispose?.Invoke(Stream.StreamIndex);
            GC.SuppressFinalize(this);
        }
    }
}

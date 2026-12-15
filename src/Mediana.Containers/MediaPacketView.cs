// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Containers
{
    /// <summary>Packet borrowed for a single synchronous callback. Retain it to use it after the callback.</summary>
    public readonly ref struct MediaPacketView
    {
        private readonly MediaPacket? packet;
        private readonly SequentialInputWindow? window;
        private readonly int offset;

        internal MediaPacketView(MediaPacket packet)
        {
            this.packet = packet;
            StreamIndex = packet.StreamIndex;
            Data = packet.Data.Span;
            PresentationTime = packet.PresentationTime;
            DecodeTime = packet.DecodeTime;
        }

        internal MediaPacketView(int streamIndex, SequentialInputWindow window, int start, int length,
            MediaTimestamp? presentationTime, MediaTimestamp? decodeTime)
        {
            this.window = window;
            offset = window.Start + start;
            StreamIndex = streamIndex;
            Data = window.Available.Span.Slice(start, length);
            PresentationTime = presentationTime;
            DecodeTime = decodeTime;
        }

        public int StreamIndex { get; }
        public ReadOnlySpan<byte> Data { get; }
        public MediaTimestamp? PresentationTime { get; }
        public MediaTimestamp? DecodeTime { get; }
        public MediaDuration? Duration => packet?.Duration;
        public bool? IsKeyFrame => packet?.IsKeyFrame;
        public int SideDataCount => packet?.SideDataCount ?? 0;

        public ReadOnlySpan<byte> GetSideData(int index, out string kind)
        {
            if (packet is null) { throw new ArgumentOutOfRangeException(nameof(index)); }
            MediaPacketSideDataView entry = packet.GetSideData(index);
            kind = entry.Kind;
            return entry.Data.Span;
        }

        /// <summary>Returns an independent packet lease without copying the payload. Dispose the lease when finished.</summary>
        public MediaPacket Retain()
        {
            if (packet is not null) { return packet.Retain(); }
            if (window is null) { throw new InvalidOperationException("The packet view is uninitialized."); }
            return new(StreamIndex, window.Buffer, offset, Data.Length, PresentationTime, DecodeTime, Duration, IsKeyFrame, null);
        }
    }
}

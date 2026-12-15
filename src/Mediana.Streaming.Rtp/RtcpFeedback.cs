// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Borrowed transport or payload feedback. Append the written packet to a compound RTCP report
    /// unless the session permits reduced-size RTCP.</summary>
    public readonly ref struct RtcpFeedback
    {
        internal const byte Transport = 205;
        internal const byte Payload = 206;
        private const int HeaderBytes = 12;
        private const int NackBytes = 4;
        private const int FirBytes = 8;
        private const int MaxBytes = (ushort.MaxValue + 1) * 4;
        private readonly ReadOnlySpan<byte> entries;

        private RtcpFeedback(RtcpFeedbackKind kind, ReadOnlySpan<byte> data)
        {
            Kind = kind;
            SenderSource = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
            MediaSource = BinaryPrimitives.ReadUInt32BigEndian(data[8..]);
            entries = data[HeaderBytes..];
            switch (kind)
            {
                case RtcpFeedbackKind.GenericNack:
                    NackCount = entries.Length / NackBytes;
                    break;
                case RtcpFeedbackKind.FullIntraRequest:
                    FullIntraRequestCount = entries.Length / FirBytes;
                    break;
                case RtcpFeedbackKind.PictureLossIndication:
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        public RtcpFeedbackKind Kind { get; }
        public uint SenderSource { get; }
        public uint MediaSource { get; }
        public int NackCount { get; }
        public int FullIntraRequestCount { get; }
        public RtcpLostSequences LostSequences => new(entries[..(NackCount * NackBytes)]);

        public RtcpNack GetNack(int index)
        {
            if ((uint)index >= (uint)NackCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            uint block = BinaryPrimitives.ReadUInt32BigEndian(entries[(index * NackBytes)..]);
            return new((ushort)(block >> 16), unchecked((ushort)block));
        }

        public RtcpFullIntraRequest GetFullIntraRequest(int index)
        {
            if ((uint)index >= (uint)FullIntraRequestCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            ReadOnlySpan<byte> entry = entries[(index * FirBytes)..];
            return new(BinaryPrimitives.ReadUInt32BigEndian(entry), entry[4]);
        }

        internal static bool TryRead(ReadOnlySpan<byte> data, out RtcpFeedback feedback)
        {
            if (data.Length >= HeaderBytes)
            {
                int bytes = data.Length - HeaderBytes;
                switch (data[1], data[0] & 31)
                {
                    case (Transport, 1) when bytes >= NackBytes:
                        feedback = new(RtcpFeedbackKind.GenericNack, data);
                        return true;
                    case (Payload, 1) when bytes == 0:
                        feedback = new(RtcpFeedbackKind.PictureLossIndication, data);
                        return true;
                    case (Payload, 4) when bytes >= FirBytes && bytes % FirBytes == 0 &&
                        BinaryPrimitives.ReadUInt32BigEndian(data[8..]) == 0:
                        feedback = new(RtcpFeedbackKind.FullIntraRequest, data);
                        return true;
                }
            }
            feedback = default;
            return false;
        }

        public static int WriteNack(uint sender, uint media, ReadOnlySpan<RtcpNack> requests, Span<byte> destination)
        {
            int length = GetLength(requests.Length, NackBytes);
            WriteHeader(destination[..length], Transport, 1, sender, media);
            int offset = HeaderBytes;
            foreach (RtcpNack entry in requests)
            {
                BinaryPrimitives.WriteUInt32BigEndian(destination[offset..], ((uint)entry.PacketId << 16) | entry.Bitmask);
                offset += NackBytes;
            }
            return length;
        }

        public static int WritePictureLossIndication(uint sender, uint media, Span<byte> destination)
        {
            WriteHeader(destination[..HeaderBytes], Payload, 1, sender, media);
            return HeaderBytes;
        }

        public static int WriteFullIntraRequest(uint sender, ReadOnlySpan<RtcpFullIntraRequest> requests, Span<byte> destination)
        {
            int length = GetLength(requests.Length, FirBytes);
            WriteHeader(destination[..length], Payload, 4, sender, 0);
            int offset = HeaderBytes;
            foreach (RtcpFullIntraRequest entry in requests)
            {
                BinaryPrimitives.WriteUInt32BigEndian(destination[offset..], entry.SynchronizationSource);
                BinaryPrimitives.WriteUInt32BigEndian(destination[(offset + 4)..], (uint)entry.Sequence << 24);
                offset += FirBytes;
            }
            return length;
        }

        private static int GetLength(int count, int size)
        {
            if (count == 0 || count > (MaxBytes - HeaderBytes) / size)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }
            return HeaderBytes + size * count;
        }

        private static void WriteHeader(Span<byte> packet, byte type, byte format, uint sender, uint media)
        {
            RtcpPackets.WriteHeader(packet, type, format, sender);
            BinaryPrimitives.WriteUInt32BigEndian(packet[8..], media);
        }
    }
}

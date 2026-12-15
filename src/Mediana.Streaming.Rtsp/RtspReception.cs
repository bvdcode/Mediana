// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspReception(int clockRate)
    {
        private readonly Lock gate = new();
        private readonly long start = Stopwatch.GetTimestamp();
        private RtcpReceptionStatistics? statistics;
        private string? canonicalName;
        private uint? receiverId;
        private bool receivedMedia;

        public void RecordPacket(RtpPacket packet)
        {
            uint arrival = unchecked((uint)(long)(Stopwatch.GetElapsedTime(start).TotalSeconds * clockRate));
            lock (gate)
            {
                if (statistics?.SynchronizationSource != packet.SynchronizationSource)
                {
                    statistics = new(packet.SynchronizationSource);
                    canonicalName = null;
                }
                statistics.RecordPacket(packet.Sequence, packet.Timestamp, arrival);
                receivedMedia = true;
            }
        }

        public bool ReadControl(ReadOnlySpan<byte> data)
        {
            lock (gate)
            {
                while (RtcpPacket.TryRead(data, out RtcpPacket packet))
                {
                    if (packet.TryGetSenderReport(out RtcpSenderReport sender))
                    {
                        if (!receivedMedia && statistics?.SynchronizationSource != sender.SynchronizationSource)
                        {
                            statistics = new(sender.SynchronizationSource);
                            canonicalName = null;
                        }
                        statistics?.RecordSenderReport(sender);
                    }
                    if (statistics is not null)
                    {
                        uint source = statistics.SynchronizationSource;
                        if (packet.TryGetCanonicalName(source, out ReadOnlySpan<byte> name))
                        {
                            canonicalName = Encoding.UTF8.GetString(name);
                        }
                        if (receivedMedia && packet.ContainsGoodbye(source))
                        {
                            return true;
                        }
                    }
                    data = data[packet.Length..];
                }
                return false;
            }
        }

        public RtspReceptionInfo? Snapshot(uint origin)
        {
            lock (gate)
            {
                if (statistics?.CurrentReport is not RtcpReceptionReport report)
                {
                    return null;
                }
                return new(report, statistics.LastSenderReport, canonicalName, origin, clockRate);
            }
        }

        public int WriteReport(ReadOnlySpan<byte> name, Span<byte> output)
        {
            lock (gate)
            {
                if (statistics is null || !receivedMedia)
                {
                    return 0;
                }
                Span<byte> random = stackalloc byte[4];
                while (receiverId is null || receiverId == statistics.SynchronizationSource)
                {
                    RandomNumberGenerator.Fill(random);
                    receiverId = BinaryPrimitives.ReadUInt32BigEndian(random);
                }
                if (statistics.TryTakeReport(out RtcpReceptionReport report))
                {
                    return RtcpPackets.WriteReceiverReport(receiverId.Value, [report], name, output);
                }
                return RtcpPackets.WriteReceiverReport(receiverId.Value, [], name, output);
            }
        }
    }
}

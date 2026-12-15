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
        private RtcpReceptionStatistics? repairs;
        private volatile bool sentEarly;
        private bool deferReport;
        private string? canonicalName;
        private uint? receiverId;
        private bool receivedMedia;

        public bool CanSendEarly => !sentEarly;

        public void RecordPacket(RtpPacket packet, bool retransmission = false)
        {
            uint arrival = unchecked((uint)(long)(Stopwatch.GetElapsedTime(start).TotalSeconds * clockRate));
            lock (gate)
            {
                if (retransmission)
                {
                    repairs ??= new(packet.SynchronizationSource);
                    repairs.RecordPacket(packet.Sequence, packet.Timestamp, arrival);
                    return;
                }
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
                        repairs?.RecordSenderReport(sender);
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
                return new(report, statistics.LastSenderReport, canonicalName, origin, clockRate)
                {
                    Retransmission = repairs?.CurrentReport
                };
            }
        }

        public uint GetReceiverId()
        {
            lock (gate)
            {
                return EnsureReceiverId();
            }
        }

        private uint EnsureReceiverId()
        {
            Span<byte> random = stackalloc byte[4];
            while (receiverId is null || receiverId == statistics?.SynchronizationSource ||
                receiverId == repairs?.SynchronizationSource)
            {
                RandomNumberGenerator.Fill(random);
                receiverId = BinaryPrimitives.ReadUInt32BigEndian(random);
            }
            return receiverId.Value;
        }

        public int WriteReport(ReadOnlySpan<byte> name, Span<byte> output, ReadOnlySpan<RtcpNack> requests = default)
        {
            lock (gate)
            {
                if (statistics is null || !receivedMedia)
                {
                    return 0;
                }
                if (requests.IsEmpty)
                {
                    if (deferReport)
                    {
                        deferReport = false;
                        return 0;
                    }
                    sentEarly = false;
                }
                else if (sentEarly)
                {
                    return 0;
                }

                uint sender = EnsureReceiverId();
                Span<RtcpReceptionReport> reports = stackalloc RtcpReceptionReport[2];
                int count = 0;
                if (statistics.TryTakeReport(out RtcpReceptionReport report))
                {
                    reports[count++] = report;
                }
                if (repairs is not null && repairs.TryTakeReport(out RtcpReceptionReport repairReport))
                {
                    reports[count++] = repairReport;
                }
                int length = RtcpPackets.WriteReceiverReport(sender, reports[..count], name, output);
                if (!requests.IsEmpty)
                {
                    length += RtcpFeedback.WriteNack(sender, statistics.SynchronizationSource, requests, output[length..]);
                    // RFC 4585 section 3.5.2: an early compound replaces the next regular transmission.
                    sentEarly = true;
                    deferReport = true;
                }
                return length;
            }
        }
    }
}

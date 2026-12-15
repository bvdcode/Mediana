// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Diagnostics;
using System.Net.Sockets;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspUdpFeedback(TimeSpan window, TimeSpan holdoff, RtpRetransmissionFormat? format,
        IReadOnlyDictionary<uint, uint> sources)
    {
        internal const int DatagramBytes = 1280 - 40 - 8; // IPv6 minimum MTU less IPv6 and UDP headers.
        private const int NackEntries = (DatagramBytes - RtspControlLoop.CompoundBytes - 12) / 4;
        private readonly RtcpNack[] requests = new RtcpNack[NackEntries];
        private readonly byte[] compound = new byte[DatagramBytes];
        private uint? repairSource;
        private int outstanding;
        private long requestedAt;
        private TimeSpan lifetime;

        public async ValueTask<TimeSpan?> RequestAsync(RtpReorderBuffer reorder, TimeSpan remaining, Socket control,
            RtspReception reception, ReadOnlyMemory<byte> name, CancellationToken cancellationToken)
        {
            TimeSpan untilRequest = remaining - (window - holdoff);
            if (untilRequest > TimeSpan.Zero)
            {
                return untilRequest;
            }

            // The oldest gap starts the timer. Include newer gaps in the same early report.
            outstanding = reorder.GetPendingNacks(requests);
            if (outstanding > 0)
            {
                int length = reception.WriteReport(name.Span, compound, requests.AsSpan(0, outstanding));
                if (length > 0)
                {
                    requestedAt = Stopwatch.GetTimestamp();
                    lifetime = remaining;
                    await control.SendAsync(compound.AsMemory(0, length), SocketFlags.None, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            return reorder.TimeUntilReady();
        }

        public bool TryRestore(RtpPacket packet, RtpReorderBuffer reorder, out RtpPacket original)
        {
            original = default;
            if (outstanding == 0 || format is not RtpRetransmissionFormat mapping ||
                reorder.SynchronizationSource is not uint source || packet.SynchronizationSource == source ||
                (repairSource is uint bound && packet.SynchronizationSource != bound) ||
                (sources.Count > 0 && (!sources.TryGetValue(source, out uint expected) || packet.SynchronizationSource != expected)) ||
                Stopwatch.GetElapsedTime(requestedAt) >= lifetime ||
                !mapping.TryRestore(packet, source, out RtpPacket restored) || !reorder.IsMissing(restored.Sequence))
            {
                return false;
            }
            foreach (RtcpNack request in requests.AsSpan(0, outstanding))
            {
                if (request.Contains(restored.Sequence))
                {
                    repairSource ??= packet.SynchronizationSource;
                    original = restored;
                    return true;
                }
            }
            return false;
        }
    }
}

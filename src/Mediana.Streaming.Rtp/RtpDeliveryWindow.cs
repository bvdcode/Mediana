// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Streaming.Rtp
{
    internal struct RtpDeliveryWindow
    {
        private const long GroupTicks = 5 * TimeSpan.TicksPerMillisecond;
        private const long ArrivalTicks = 250 * TimeSpan.TicksPerMicrosecond;
        private const double ConfidenceFactor = 3;
        private const int MinimumGroups = 4;
        private const long ProbeTicks = 50 * TimeSpan.TicksPerMillisecond;
        private const long MinimumDelayIncrease = 30 * TimeSpan.TicksPerMillisecond;
        private const double SevereDeficit = 0.30;
        private long firstSent;
        private uint firstArrival;
        private long groupStart;
        private long latestSent;
        private long latestArrival;
        private long deliveredBytes;
        private long firstBytes;
        private long earliest;
        private long latest;
        private bool started;
        private int groups;
        private double sumSend;
        private double sumDelay;
        private double sumSquares;
        private double sumDelaySquares;
        private double sumProducts;
        private long probeArrival;
        private long probeSent;
        private long probeBytes;
        private long probeLost;
        private long probeReceived;
        private int probeGroups;

        public long Received { get; private set; }
        public long Lost { get; private set; }

        public void ReportLoss() => Lost++;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Receive(long sentTicks, int bytes, uint arrival, bool timed, bool recovered)
        {
            if (recovered)
            {
                Lost--;
            }
            Received++;
            if (!timed)
            {
                return;
            }
            deliveredBytes += bytes;
            if (!started)
            {
                firstBytes = bytes;
                started = true;
                firstSent = sentTicks;
                firstArrival = arrival;
                return;
            }
            long sent = sentTicks - firstSent;
            // The 24-bit clock and the 8-bit subinterval form one wrapping 32-bit clock.
            long arrived = unchecked((int)(arrival - firstArrival)) * ArrivalTicks;
            if (arrived < earliest)
            {
                earliest = arrived;
                firstBytes = bytes;
            }
            latest = Math.Max(latest, arrived);
            if (arrived < latestArrival || sent < latestSent)
            {
                return;
            }
            if (sent - groupStart >= GroupTicks)
            {
                FinishGroup();
                groupStart = sent;
            }
            latestSent = sent;
            latestArrival = arrived;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void FinishGroup()
        {
            double send = latestSent;
            double delay = latestArrival - send;
            sumSend += send;
            sumDelay += delay;
            sumSquares += send * send;
            sumDelaySquares += delay * delay;
            sumProducts += send * delay;
            groups++;
        }

        public int? DeliveryBitRate => latest > earliest
            ? DeliveryRate(deliveredBytes - firstBytes, latest - earliest)
            : null;

        private static int DeliveryRate(long bytes, long ticks) =>
            (int)Math.Min(int.MaxValue, bytes * (8.0 * TimeSpan.TicksPerSecond) / ticks);

        /// <summary>Track a short interval between feedback messages to detect a sudden
        /// capacity drop even when the full window includes a faster part of the path.</summary>
        public bool TryMeasureCongestion(int target, out int delivery, out TimeSpan growth)
        {
            delivery = 0;
            growth = default;
            long elapsed = latestArrival - probeArrival;
            if (!started || (probeBytes != 0 && (elapsed < ProbeTicks || groups - probeGroups < MinimumGroups)))
            {
                return false;
            }
            long change = elapsed - (latestSent - probeSent);
            long losses = Lost - probeLost;
            bool saturated = losses > 0 && losses >= SevereDeficit * (Received - probeReceived + losses);
            bool measured = probeBytes != 0 &&
                (change >= Math.Max(MinimumDelayIncrease, SevereDeficit * elapsed) || saturated);
            if (measured)
            {
                delivery = DeliveryRate(deliveredBytes - probeBytes, elapsed);
                growth = TimeSpan.FromTicks(change);
            }
            probeArrival = latestArrival;
            probeSent = latestSent;
            probeBytes = deliveredBytes;
            probeLost = Lost;
            probeReceived = Received;
            probeGroups = groups;
            return measured && delivery < target * (1 - SevereDeficit);
        }

        /// <summary>Least-squares change in transit time across packet groups. Ignore slopes
        /// within the estimated noise of the fit or less than a single pacing group.</summary>
        public TimeSpan? Finish()
        {
            FinishGroup();
            if (groups < MinimumGroups)
            {
                return null;
            }
            double variance = sumSquares - sumSend * sumSend / groups;
            double covariance = sumProducts - sumSend * sumDelay / groups;
            double slope = covariance / variance;
            double residual = sumDelaySquares - sumDelay * sumDelay / groups - slope * covariance;
            double growth = slope * latestSent;
            if (Math.Abs(growth) < GroupTicks ||
                slope * slope * variance * (groups - 2) <= ConfidenceFactor * ConfidenceFactor * residual)
            {
                return TimeSpan.Zero;
            }
            return TimeSpan.FromTicks((long)Math.Clamp(growth, -latestSent, latestArrival));
        }
    }
}

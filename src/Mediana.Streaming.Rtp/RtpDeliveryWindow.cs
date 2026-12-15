// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    internal struct RtpDeliveryWindow
    {
        private const long GroupTicks = 5 * TimeSpan.TicksPerMillisecond;
        private const long ArrivalTicks = 250 * TimeSpan.TicksPerMicrosecond;
        private const double ConfidenceFactor = 3;
        private const int MinimumGroups = 4;
        private long firstSent;
        private uint firstArrival;
        private long groupStart;
        private long latestSent;
        private long latestArrival;
        private long bytesAfterFirst;
        private bool started;
        private int groups;
        private double sumSend;
        private double sumDelay;
        private double sumSquares;
        private double sumDelaySquares;
        private double sumProducts;

        public long Received { get; private set; }
        public long Lost { get; private set; }

        public void ReportLoss() => Lost++;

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
            if (!started)
            {
                started = true;
                firstSent = sentTicks;
                firstArrival = arrival;
                return;
            }
            long sent = sentTicks - firstSent;
            // The 24-bit clock and the 8-bit subinterval form one wrapping 32-bit clock.
            long arrived = unchecked((int)(arrival - firstArrival)) * ArrivalTicks;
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
            bytesAfterFirst += bytes;
        }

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

        public int? DeliveryBitRate => latestArrival > 0
            ? (int)Math.Min(int.MaxValue, bytesAfterFirst * (8.0 * TimeSpan.TicksPerSecond) / latestArrival)
            : null;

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

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Text;
using System.Diagnostics;
using System.Security.Cryptography;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    /// <summary>Serializes session keep-alives and RTCP writes on the RTSP connection.</summary>
    internal static class RtspControlLoop
    {
        private const int CanonicalNameBytes = 16;
        private const int InterleavedHeaderBytes = 4;
        private const int ReceiverReportBytes = 8 + 2 * 24;
        private const int DescriptionBytes = 12 + CanonicalNameBytes;

        internal const int CompoundBytes = ReceiverReportBytes + DescriptionBytes;

        public static async Task RunAsync(RtspConnection connection, Uri address, RtspSessionIdentity session,
            RtspTrack[] tracks, byte[] name, CancellationToken cancellationToken)
        {
            try
            {
                TimeSpan interval = session.Timeout / 2;
                TimeSpan keepAlive = interval;
                long start = Stopwatch.GetTimestamp();
                TimeSpan[] deadlines = new TimeSpan[tracks.Length];
                byte[] buffer = [];
                if (tracks.Length != 0)
                {
                    buffer = new byte[InterleavedHeaderBytes + CompoundBytes + SrtpSender.RtcpOverhead];
                    for (int i = 0; i < tracks.Length; i++)
                    {
                        deadlines[i] = ReportInterval(initial: true);
                    }
                }
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    TimeSpan now = Stopwatch.GetElapsedTime(start);
                    if (now >= keepAlive)
                    {
                        await connection.SendAsync("OPTIONS", address, session.Header, cancellationToken).ConfigureAwait(false);
                        keepAlive = Stopwatch.GetElapsedTime(start) + interval;
                    }
                    TimeSpan next = keepAlive;
                    for (int i = 0; i < tracks.Length; i++)
                    {
                        if (tracks[i].Ended)
                        {
                            continue;
                        }
                        if (now >= deadlines[i])
                        {
                            await tracks[i].SendReportAsync(connection, name, buffer, cancellationToken).ConfigureAwait(false);
                            deadlines[i] = Stopwatch.GetElapsedTime(start) + ReportInterval(initial: false);
                        }
                        if (deadlines[i] < next)
                        {
                            next = deadlines[i];
                        }
                    }
                    TimeSpan remaining = next - Stopwatch.GetElapsedTime(start);
                    if (remaining > TimeSpan.Zero)
                    {
                        int milliseconds = (int)Math.Min(int.MaxValue, Math.Ceiling(remaining.TotalMilliseconds));
                        await Task.Delay(milliseconds, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    connection.Abort();
                }
            }
        }

        private static TimeSpan ReportInterval(bool initial)
        {
            // RFC 3550 unicast minimum, randomized independently for each RTP session.
            double seconds = initial ? 2.5 : 5;
            return TimeSpan.FromSeconds(seconds * (0.5 + Random.Shared.NextDouble()));
        }

        public static byte[] CreateCanonicalName()
        {
            Span<byte> random = stackalloc byte[12];
            RandomNumberGenerator.Fill(random);
            byte[] name = new byte[CanonicalNameBytes];
            Base64.EncodeToUtf8(random, name, out _, out _);
            return name;
        }
    }
}

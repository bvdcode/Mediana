// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Text;
using System.Diagnostics;
using System.Security.Cryptography;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    /// <summary>Serializes session keep-alives and RTCP writes on the RTSP connection.</summary>
    internal class RtspControlLoop(RtspConnection connection, Uri address, RtspSessionIdentity session,
        RtspTrack[] tracks, byte[] name) : IDisposable
    {
        private const int CanonicalNameBytes = 16;
        private const int InterleavedHeaderBytes = 4;
        private const int ReceiverReportBytes = 8 + 2 * 24;
        private const int DescriptionBytes = 12 + CanonicalNameBytes;

        internal const int CompoundBytes = ReceiverReportBytes + DescriptionBytes;

        private readonly SemaphoreSlim writer = new(1, 1);
        private readonly TimeSpan[] deadlines = new TimeSpan[tracks.Length];
        private readonly byte[] buffer = tracks.Length == 0 ? [] :
            new byte[InterleavedHeaderBytes + CompoundBytes + SrtpSender.RtcpOverhead];
        private readonly long start = Stopwatch.GetTimestamp();
        private int pendingSequence;

        public async ValueTask HandleResponseAsync(RtspMessage response, CancellationToken cancellationToken)
        {
            await writer.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (pendingSequence != 0 && RtspConnection.ReadSequence(response) == pendingSequence)
                {
                    pendingSequence = 0;
                    if (connection.TryAuthenticate(response))
                    {
                        await connection.SendAsync("OPTIONS", address, session.Header, cancellationToken).ConfigureAwait(false);
                        return;
                    }
                }
                RtspConnection.EnsureSuccess(response, "keep-alive");
            }
            finally
            {
                writer.Release();
            }
        }

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            try
            {
                TimeSpan interval = session.Timeout / 2;
                TimeSpan keepAlive = interval;
                for (int i = 0; i < tracks.Length; i++)
                {
                    deadlines[i] = ReportInterval(initial: true);
                }
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    TimeSpan now = Stopwatch.GetElapsedTime(start);
                    TimeSpan next;
                    await writer.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        if (now >= keepAlive)
                        {
                            pendingSequence = await connection.SendAsync("OPTIONS", address, session.Header, cancellationToken)
                                .ConfigureAwait(false);
                            keepAlive = Stopwatch.GetElapsedTime(start) + interval;
                        }
                        next = await SendReportsAsync(now, keepAlive, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    finally
                    {
                        writer.Release();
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

        private async ValueTask<TimeSpan> SendReportsAsync(TimeSpan now, TimeSpan next, CancellationToken cancellationToken)
        {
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
            return next;
        }

        public void Dispose()
        {
            writer.Dispose();
            GC.SuppressFinalize(this);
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

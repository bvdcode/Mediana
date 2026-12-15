// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Diagnostics;
using System.Net.Sockets;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspTransportFeedback(byte id, bool onRequest, RtspTransportFeedbackOptions options,
        MediaBufferAllocator allocator) : IDisposable
    {
        private readonly long start = Stopwatch.GetTimestamp();
        private readonly byte[] datagram = new byte[RtspUdpFeedback.DatagramBytes];
        private RtpTransportRecorder? recorder;
        private TimeSpan deadline;
        private uint mediaSource;

        public TimeSpan? TimeUntilDue
        {
            get
            {
                if (recorder is null || recorder.PendingCount == 0)
                {
                    return null;
                }
                TimeSpan left = deadline - Stopwatch.GetElapsedTime(start);
                return left > TimeSpan.Zero ? left : TimeSpan.Zero;
            }
        }

        public void Observe(RtpPacket packet, RtspReception reception, uint source)
        {
            if (!RtpTransportSequence.TryRead(packet, id, out RtpTransportSequence sequence))
            {
                return;
            }
            TimeSpan now = Stopwatch.GetElapsedTime(start);
            recorder ??= new(reception.GetReceiverId(), options.HistoryPackets, allocator, onRequest);
            bool empty = recorder.PendingCount == 0;
            if (recorder.Record(sequence, now) && empty)
            {
                mediaSource = source;
                deadline = onRequest ? now : now + options.Interval;
            }
        }

        public async ValueTask SendDueAsync(Socket control, ReadOnlyMemory<byte> name, CancellationToken cancellationToken)
        {
            if (recorder is null || TimeUntilDue != TimeSpan.Zero)
            {
                return;
            }
            int prefix = RtcpPackets.WriteReceiverReport(recorder.SenderSource, [], name.Span, datagram);
            while (recorder.TryWriteFeedback(mediaSource, datagram.AsSpan(prefix), out int bytes))
            {
                await control.SendAsync(datagram.AsMemory(0, prefix + bytes), SocketFlags.None, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        public void Dispose()
        {
            recorder?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}

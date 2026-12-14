// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Streaming.Rtp
{
    internal class RtpAacEmission : IDisposable
    {
        private readonly PriorityQueue<MediaPacket, long> queued = new();
        private readonly TimeBase clock;
        private readonly long unitTicks;
        private readonly long rtpTicks;
        private readonly long displacement;
        private long highestDecodeTime = long.MinValue;
        private long? nextDecodeTime;
        private bool complete;

        public RtpAacEmission(EncodedStreamInfo stream, AacConfiguration configuration, int constantDuration, int maxDisplacement)
        {
            Stream = stream;
            clock = TimeBase.Common(stream.TimeBase, new TimeBase(1, configuration.SampleRate));
            rtpTicks = clock.Denominator / stream.TimeBase.Denominator;
            unitTicks = constantDuration == 0
                ? (long)configuration.SamplesPerFrame * (clock.Denominator / configuration.SampleRate)
                : (long)constantDuration * rtpTicks;
            displacement = maxDisplacement * rtpTicks;
        }

        public EncodedStreamInfo Stream { get; }

        public void Add(MediaBuffer payload, MediaTimestamp timestamp, long index, int? compositionDelta = null,
            int decodeDelta = 0, bool? randomAccess = null)
        {
            long origin = checked(timestamp.Value * rtpTicks);
            long pts = compositionDelta is int offset ? checked(origin + offset * rtpTicks) : checked(origin + index * unitTicks);
            long dts = checked(pts + decodeDelta * rtpTicks);
            if (nextDecodeTime is long next && dts < next)
            {
                return;
            }
            MediaPacket packet = new(Stream.StreamIndex, payload, new MediaTimestamp(pts, clock), new MediaTimestamp(dts, clock),
                new MediaDuration(unitTicks, clock), isKeyFrame: randomAccess);
            bool added = false;
            try
            {
                queued.Enqueue(packet, dts);
                added = true;
                highestDecodeTime = Math.Max(highestDecodeTime, dts);
            }
            finally
            {
                if (!added)
                {
                    packet.Dispose();
                }
            }
        }

        public MediaPacket? Read()
        {
            while (queued.TryPeek(out MediaPacket? packet, out long time))
            {
                if (displacement != 0 && nextDecodeTime is long next && time < next)
                {
                    queued.Dequeue().Dispose();
                    continue;
                }
                if (displacement == 0 || complete || nextDecodeTime == time ||
                    (Int128)highestDecodeTime - time >= displacement)
                {
                    nextDecodeTime = displacement == 0 ? null : checked(time + unitTicks);
                    return queued.Dequeue();
                }
                break;
            }
            return null;
        }

        public void CompleteInput() => complete = true;

        public void Dispose()
        {
            while (queued.TryDequeue(out MediaPacket? packet, out _))
            {
                packet.Dispose();
            }
            GC.SuppressFinalize(this);
        }
    }
}

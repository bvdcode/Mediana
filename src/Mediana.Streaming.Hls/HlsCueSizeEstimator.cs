// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    internal class HlsCueSizeEstimator
    {
        private readonly MpegTsSizeEstimator? transport;
        private readonly int videoIndex;
        private readonly MediaDuration videoPeriod;
        private readonly HlsEncodedAudioTrack? encodedAudio;
        private readonly HlsAudioTrack? copiedAudio;

        public HlsCueSizeEstimator(IContainerCueIndex index, MediaBufferAllocator allocator, HlsVodOptions options,
            MediaTimeRange presentation)
        {
            EncodedStreamInfo video = index.Streams.Single(stream => stream.StreamIndex == index.VideoStreamIndex);
            if (video.DefaultFrameDuration is not MediaDuration period) { return; }
            videoPeriod = period;
            EncodedStreamInfo? audio = HlsTrackPlanner.SelectAudio(index.Streams, options);
            HlsAacEncoding? encoding = HlsTrackPlanner.ResolveAudio(audio, allocator, options, out _, declarationsOnly: true);
            if (encoding is not null)
            {
                encodedAudio = new(encoding, presentation, allocator, 1, 2);
                audio = encodedAudio.Definition.Stream;
            }
            else if (audio is not null)
            {
                // Some containers supply MPEG audio headers only in the first packet.
                if (audio.Configuration.IsEmpty) { return; }
                copiedAudio = new(audio);
            }
            transport = HlsVodIndex.CreateEstimator(video, audio, allocator, options, encodedAudio is null, out videoIndex);
        }

        public HlsCueSizeEstimate Estimate(HlsVideoWindow window, int cueCount, ContainerCueExtent extent)
        {
            if (transport is null) { return new(window.Number, extent.WindowBytes, null); }
            transport.Reset();
            long pictures = Math.Max(cueCount, PacketCount(window.Duration, videoPeriod));
            // Charge all interleaved bytes once at the AVC expansion rate, including unselected tracks.
            transport.AddPacketTotals(videoIndex, pictures, extent.MediaBytes, window.Start, window.End);
            if (copiedAudio is not null)
            {
                long packets = PacketCount(window.Duration, copiedAudio.CodedDuration);
                transport.AddPacketTotals(copiedAudio.Stream.StreamIndex, packets, 0, window.Start, window.End);
            }
            encodedAudio?.Estimate(transport, window);
            return new(window.Number, extent.WindowBytes, transport.Estimate().MaximumBytes);
        }

        private static long PacketCount(MediaDuration duration, MediaDuration period)
        {
            Int128 ticks = (Int128)duration.Value * duration.TimeBase.Numerator * period.TimeBase.Denominator;
            Int128 step = (Int128)period.Value * period.TimeBase.Numerator * duration.TimeBase.Denominator;
            return checked((long)(1 + (ticks - 1) / step));
        }
    }
}

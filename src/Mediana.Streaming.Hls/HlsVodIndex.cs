// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana.Streaming.Hls
{
    internal static class HlsVodIndex
    {
        public static MpegTsSizeEstimator CreateEstimator(EncodedStreamInfo video, EncodedStreamInfo? audio,
            MediaBufferAllocator allocator, HlsVodOptions options, bool indexed, out int videoIndex)
        {
            if (audio?.StreamIndex == video.StreamIndex)
            {
                video = new(0, video.Kind, video.CodecId, video.Format, video.TimeBase, video.Configuration.Span,
                    video.DisplayMatrix, video.CodedDuration, video.ColorDescription, video.AspectRatioDescription);
            }
            videoIndex = video.StreamIndex;
            return new(audio is null ? [video] : [video, audio], allocator, options.Transport, indexedSegment: indexed);
        }

        public static async ValueTask<HlsVodSegment[]> BuildAsync(IIndexedPacketTimingReader reader, MediaBufferAllocator allocator,
            HlsVodOptions options, HlsVideoWindow[] windows, Mp4AvcSegment[]? video, EncodedStreamInfo? audio,
            HlsEncodedAudioTrack? encodedAudio, CancellationToken token, HlsCueSelection? cue = null)
        {
            HlsVodSegment[] result = new HlsVodSegment[windows.Length];
            int videoIndex = options.VideoStreamIndex;
            EncodedStreamInfo source = reader.Streams.Single(item => item.StreamIndex == videoIndex);
            EncodedStreamInfo? sound = encodedAudio?.Definition.Stream ?? audio;
            int transportVideo = videoIndex;
            MpegTsSizeEstimator? estimator = video is not null && reader is IIndexedPacketRangeReader
                ? CreateEstimator(source, sound, allocator, options, encodedAudio is null, out transportVideo)
                : null;
            HlsVodAudioCursor? audioCursor = audio is null ? null : HlsVodAudioCursor.Create(reader, audio, cue, token);
            MpegTsSegmentTimeline? preceding = null;
            for (int number = 0; number < windows.Length; number++)
            {
                token.ThrowIfCancellationRequested();
                HlsVideoWindow window = windows[number];
                bool last = cue?.Last ?? number + 1 == windows.Length;
                IndexedPacketRange? videoPackets = null;
                IndexedPacketRange? audioPackets = null;
                MediaTimestamp? lastVideo = null;
                MediaTimestamp boundary = window.End;
                if (video is not null)
                {
                    Mp4AvcSegment group = video[number];
                    videoPackets = new(group.FirstSample, group.SampleCount);
                    if (cue is null) { boundary = group.DecodeEnd; }
                    if (estimator is not null && reader is IIndexedPacketRangeReader ranges)
                    {
                        estimator.Reset(encodedAudio is null ? preceding : null);
                        encodedAudio?.Estimate(estimator, window);
                        for (int i = 0; i < group.SampleCount; i++)
                        {
                            int index = group.FirstSample + i;
                            ContainerPacketTiming timing = reader.GetPacketTiming(videoIndex, index, token);
                            lastVideo = AvcSegmentPlanner.DecodeTime(reader, videoIndex, index, timing, token);
                            int? bytes = await ranges.GetPacketSizeAsync(videoIndex, index, token).ConfigureAwait(false);
                            estimator.AddPacket(transportVideo, bytes, lastVideo);
                        }
                    }
                    else if (encodedAudio is null)
                    {
                        int index = group.FirstSample + group.SampleCount - 1;
                        lastVideo = AvcSegmentPlanner.DecodeTime(reader, videoIndex, index,
                            reader.GetPacketTiming(videoIndex, index, token), token);
                    }
                }
                if (audioCursor is not null)
                {
                    audioPackets = await audioCursor.ReadWindowAsync(boundary, last, estimator, token).ConfigureAwait(false);
                }
                MediaTimestamp start = window.Start.Rescale(HlsClock.Transport, TimestampRounding.NearestEven);
                long finish = window.End.Rescale(HlsClock.Transport, TimestampRounding.NearestEven).Value;
                if (last && audioCursor?.End is MediaTimestamp tail) { finish = Math.Max(finish, tail.Value); }
                if (finish <= start.Value) { throw new NotSupportedException("The segment is below MPEG-TS clock resolution."); }
                result[number] = new(window, new(checked(finish - start.Value), start.TimeBase), videoPackets,
                    audioPackets, estimator?.Estimate() ?? default)
                { Preceding = preceding };
                if (lastVideo is MediaTimestamp clockTrack)
                {
                    MediaTimestamp final = audioCursor?.LastDecodeTime is MediaTimestamp end && end.CompareTo(clockTrack) > 0 ? end : clockTrack;
                    preceding = new(final, clockTrack);
                }
            }
            return result;
        }
    }
}

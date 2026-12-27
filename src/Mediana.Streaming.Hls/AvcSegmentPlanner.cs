// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana.Streaming.Hls
{
    internal static class AvcSegmentPlanner
    {
        public static async ValueTask<Mp4AvcSegment[]> CreateAsync(IIndexedPacketTimingReader reader,
            EncodedStreamInfo stream, HlsPlanningOptions options, bool inspectPackets, MediaBufferAllocator? inspectionWorkspace,
            CancellationToken token, HlsCueSelection? window = null)
        {
            H264RandomAccessInspector inspector = new(stream);
            int video = stream.StreamIndex;
            int count = checked((int)reader.GetPacketCount(video));
            if (count == 0) { throw new NotSupportedException("AVC segment planning requires a nonempty video track."); }
            MediaTimeRange? visible = (reader as IContainerPresentationReader)?.GetPresentationRange(video, token);
            long firstVisible = visible?.Start.Rescale(stream.TimeBase, TimestampRounding.Ceiling).Value ?? long.MinValue;
            long afterVisible = visible?.End.Rescale(stream.TimeBase, TimestampRounding.Ceiling).Value ?? long.MaxValue;
            long interval = new MediaTimestamp(options.TargetDuration.Value, options.TargetDuration.TimeBase)
                .Rescale(stream.TimeBase, TimestampRounding.Ceiling).Value;
            int opening = window?.FirstVideoPacket ?? 0;
            int exclusive = window is null ? count : checked(opening + window.VideoPacketCount);
            if (opening < 0 || exclusive > count || exclusive <= opening)
            {
                throw new InvalidDataException("Invalid video packet range for the requested cue window.");
            }
            AvcSegmentState state = new(stream.TimeBase, options.MaximumSegments, opening);
            for (int packet = opening; packet < exclusive; packet++)
            {
                token.ThrowIfCancellationRequested();
                ContainerPacketTiming info = reader.GetPacketTiming(video, packet, token);
                MediaTimestamp pts = info.PresentationTime ?? throw new NotSupportedException("AVC copy requires indexed PTS.");
                MediaTimestamp dts = DecodeTime(reader, video, packet, info, token);
                MediaDuration? duration = reader is IIndexedPresentationTimingReader presentation && inspectionWorkspace is not null
                    ? presentation.GetPresentationDuration(video, packet, token) : info.Duration;
                if (duration is not { Value: > 0 } display || pts.TimeBase != stream.TimeBase ||
                    display.TimeBase != stream.TimeBase || (packet > opening && dts.CompareTo(state.PreviousDecode) <= 0) || pts.CompareTo(dts) < 0)
                {
                    throw new NotSupportedException("AVC copy requires positive picture intervals and increasing DTS at or before PTS.");
                }
                if (pts.Value < firstVisible || pts.Value >= afterVisible)
                {
                    throw new NotSupportedException("AVC stream copy would include pictures outside the track presentation interval.");
                }
                bool candidate = packet == opening || window is null && info.IsKeyFrame == true &&
                    (inspectionWorkspace is null || (Int128)pts.Value - state.Start >= interval);
                bool idr = info.IsKeyFrame == true;
                if (inspectPackets && candidate)
                {
                    idr = await InspectAsync(reader, inspector, video, packet, inspectionWorkspace, token).ConfigureAwait(false);
                }
                if (packet == opening)
                {
                    if (!idr) { throw new NotSupportedException("The AVC video track must begin with an IDR picture."); }
                    state.StartSegment(packet, pts, dts);
                }
                else if (window is null && idr && (Int128)pts.Value - state.Start >= interval)
                {
                    state.MoveToNext(packet, pts, dts);
                }
                state.Include(pts, display.Value, info.Duration?.Value ?? display.Value, dts);
            }
            if (exclusive < count)
            {
                ContainerPacketTiming next = reader.GetPacketTiming(video, exclusive, token);
                if (next.PresentationTime is not MediaTimestamp cut || cut.TimeBase != stream.TimeBase || cut.Value < state.End ||
                    !await InspectAsync(reader, inspector, video, exclusive, inspectionWorkspace, token).ConfigureAwait(false))
                {
                    throw new NotSupportedException("The next cue is not an independent AVC boundary.");
                }
                state.Close(exclusive, cut.Value, DecodeTime(reader, video, exclusive, next, token));
            }
            else
            {
                state.Close(exclusive, Math.Min(state.End, afterVisible), state.EndDecodeTime);
            }
            token.ThrowIfCancellationRequested();
            return state.ToArray();
        }

        internal static MediaTimestamp DecodeTime(IIndexedPacketTimingReader reader, int stream, long index,
            ContainerPacketTiming timing, CancellationToken token) =>
            timing.DecodeTime ?? (reader as IIndexedDecodeTimingReader)?.GetDecodeTime(stream, index, token)
                ?? throw new NotSupportedException("Stream copy requires indexed decode timestamps.");

        private static async ValueTask<bool> InspectAsync(IIndexedContainerReader reader, H264RandomAccessInspector inspector,
            int stream, int index, MediaBufferAllocator? workspace, CancellationToken token)
        {
            if (workspace is not null)
            {
                RandomAccessInspection result = await IndexedRandomAccessInspection.InspectAsync(reader, stream, index,
                    inspector, workspace, token).ConfigureAwait(false);
                if (result == RandomAccessInspection.Independent) { return true; }
                if (result == RandomAccessInspection.NotIndependent) { return false; }
            }
            using MediaPacket packet = await reader.ReadPacketAtAsync(stream, index, token).ConfigureAwait(false);
            return inspector.IsIdr(packet, token);
        }
    }
}

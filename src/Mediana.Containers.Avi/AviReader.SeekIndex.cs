// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Avi
{
    public partial class AviReader
    {
        private bool addressesReady;

        public static async ValueTask<IContainerSeekIndex> OpenSeekIndexAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, AviReadOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            AviReader reader = new(source, allocator, options ?? new());
            bool success = false;
            try
            {
                await reader.InitializeAsync(null, cancellationToken, declarationsOnly: true).ConfigureAwait(false);
                success = true;
                return new AviSeekIndex(reader);
            }
            finally
            {
                if (!success) { await reader.DisposeAsync().ConfigureAwait(false); }
            }
        }

        internal async ValueTask<IIndexedPacketTimingReader> OpenIndexedViewAsync(int? video, MediaTimeRange interval,
            CancellationToken token)
        {
            Enter();
            try
            {
                EnsureReadable();
                token.ThrowIfCancellationRequested();
                await EnsureAddressesAsync(token).ConfigureAwait(false);
                AviReader view = new(source, allocator, options) { sourceLength = sourceLength };
                bool success = false;
                try
                {
                    foreach (AviTrack track in tracks)
                    {
                        AviTrack copy = new(track.Stream, track.SampleSize, checked((uint)track.Start),
                            checked((uint)track.DeclaredDuration.Value), new(allocator));
                        view.tracks.Add(copy);
                        if (video is int selected && track.Stream.StreamIndex != selected)
                        {
                            copy.LeaveUnselected(NativeFormat);
                            continue;
                        }
                        long first = 0;
                        long exclusive = track.Packets.Count;
                        if (video.HasValue && exclusive != 0 && track.HasPresentationSlots)
                        {
                            (first, exclusive) = await FindWindowAsync(track, copy, interval, token).ConfigureAwait(false);
                        }
                        copy.CopyRange(track, first, exclusive, token);
                        if (!copy.ChunkHeadersVerified)
                        {
                            await view.ConfigurePacketIndexAsync(copy, token).ConfigureAwait(false);
                            track.RememberAvcTiming(copy, first, token);
                        }
                    }
                    view.PublishMetadata(Info.DeclaredDuration);
                    success = true;
                    return view;
                }
                finally
                {
                    if (!success) { await view.DisposeAsync().ConfigureAwait(false); }
                }
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private async ValueTask EnsureAddressesAsync(CancellationToken token)
        {
            if (addressesReady) { return; }
            try
            {
                await ReadIndexesAsync(token).ConfigureAwait(false);
                addressesReady = true;
            }
            finally
            {
                if (!addressesReady)
                {
                    foreach (AviTrack track in tracks) { track.RestartIndex(allocator); }
                }
            }
        }

        private async ValueTask<(long First, long Exclusive)> FindWindowAsync(AviTrack track, AviTrack copy,
            MediaTimeRange interval, CancellationToken token)
        {
            AviPacketIndex packets = track.Packets;
            long first = Math.Max(0, FindDecodeOrderUpperBound(track, interval.Start, packets.Count, token) - 1);
            long end = FindDecodeOrderUpperBound(track, interval.End, packets.Count, token);
            if (end > 0 && new MediaTimestamp(packets[end - 1].Time, track.Stream.TimeBase) == interval.End) { end--; }
            end = Math.Max(first + 1, end);
            using AviAvcHeaderProbe? probe = track.Stream.CodecId == "h264" ? new(source, allocator, false) : null;
            if (probe is not null && track.AvcOpening is null)
            {
                AvcParameterSets parameters = new(track.Stream.Configuration);
                await probe.PrepareChunkAsync(packets, 0, packets[0], token).ConfigureAwait(false);
                parameters.BeginPacket();
                await probe.ReadAsync(packets[0].Offset, packets[0].Length, true, parameters, token).ConfigureAwait(false);
                track.AvcOpening = parameters.SaveOpening();
            }
            if (track.AvcOpening is byte[] opening) { copy.SetConfiguration(opening); }
            while (first > 0 && !await CanRestartAsync(first).ConfigureAwait(false)) { first--; }
            while (end < packets.Count && !await CanRestartAsync(end).ConfigureAwait(false)) { end++; }
            return (first, end);

            async ValueTask<bool> CanRestartAsync(long index)
            {
                token.ThrowIfCancellationRequested();
                AviPacketEntry entry = packets[index];
                if (probe is null || entry.PresentationTime.HasValue || entry.RestartChecked) { return entry.KeyFrame; }
                if (!track.RebuiltFromMovie && !entry.KeyFrame) { return false; }
                AvcParameterSets parameters = new(copy.Stream.Configuration);
                await probe.PrepareChunkAsync(packets, index, entry, token).ConfigureAwait(false);
                parameters.BeginPacket();
                H264SliceTiming picture = await probe.ReadAsync(entry.Offset, entry.Length, true, parameters, token).ConfigureAwait(false);
                packets.Replace(index, entry with { KeyFrame = picture.IsIdr, RestartChecked = true });
                return picture.IsIdr;
            }
        }
    }
}

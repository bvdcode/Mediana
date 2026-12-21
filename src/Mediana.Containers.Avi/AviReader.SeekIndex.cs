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
        private bool indexesPrepared;
        private long[]? scanPositions;

        internal int FindDefaultVideoStream()
        {
            for (int index = 0; index < tracks.Count; index++)
            {
                if (tracks[index].Stream.Kind == MediaKind.Video) { return index; }
            }
            throw new CueIndexUnavailableException("AVI does not contain a video stream.");
        }

        internal AviCueIndex CreateCueIndex(int videoStreamIndex)
        {
            AviTrack track = Track(videoStreamIndex);
            if (track.Stream.Kind != MediaKind.Video)
            {
                throw new ArgumentException("An AVI cue index requires a video stream.", nameof(videoStreamIndex));
            }
            return new(this, track);
        }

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

        public static async ValueTask<IContainerCueIndex> OpenCueIndexAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, AviReadOptions? options = null, int? videoStreamIndex = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            AviReader reader = new(source, allocator, options ?? new());
            bool success = false;
            try
            {
                await reader.InitializeAsync(null, cancellationToken, declarationsOnly: true).ConfigureAwait(false);
                int video = videoStreamIndex ?? reader.FindDefaultVideoStream();
                AviCueIndex index = reader.CreateCueIndex(video);
                success = true;
                return index;
            }
            finally
            {
                if (!success) { await reader.DisposeAsync().ConfigureAwait(false); }
            }
        }

        internal async ValueTask<IIndexedPacketTimingReader> OpenIndexedViewAsync(int? video, MediaTimeRange interval,
            CancellationToken token, bool includeOtherTracks = false)
        {
            Enter();
            try
            {
                EnsureReadable();
                token.ThrowIfCancellationRequested();
                await EnsureAddressesAsync(video, interval, includeOtherTracks, token).ConfigureAwait(false);
                AviReader view = new(source, allocator, options) { sourceLength = sourceLength };
                bool success = false;
                try
                {
                    foreach (AviTrack track in tracks)
                    {
                        AviTrack copy = new(track.Stream, track.SampleSize, checked((uint)track.Start),
                            checked((uint)track.DeclaredDuration.Value), new(allocator));
                        view.tracks.Add(copy);
                        if (video is int selected && !includeOtherTracks && track.Stream.StreamIndex != selected)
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

        private async ValueTask EnsureAddressesAsync(int? video, MediaTimeRange interval, bool includeOtherTracks,
            CancellationToken token)
        {
            await PrepareIndexesAsync(token).ConfigureAwait(false);
            if (addressesReady) { return; }
            if (video is null)
            {
                await ScanMissingAsync(null, null, token).ConfigureAwait(false);
                addressesReady = true;
                return;
            }
            AviTrack track = Track(video.Value);
            bool missingVideo = track.RebuiltFromMovie;
            bool missingOther = includeOtherTracks && tracks.Any(static item => item.RebuiltFromMovie);
            bool videoReached = !missingVideo ||
                new MediaTimestamp(track.Time, track.Stream.TimeBase).CompareTo(interval.End) >= 0;
            if (!missingOther && videoReached)
            {
                return;
            }
            if (videoReached)
            {
                await ScanMissingAsync(null, null, token).ConfigureAwait(false);
            }
            else
            {
                await ScanMissingAsync(video, interval, token).ConfigureAwait(false);
            }
        }

        private async ValueTask PrepareIndexesAsync(CancellationToken token)
        {
            if (indexesPrepared) { return; }
            try
            {
                foreach (AviTrack track in tracks)
                {
                    if (track.IndexPackets && track.Index is AviChunk index)
                    {
                        await ReadOpenDmlIndexAsync(track, index, token).ConfigureAwait(false);
                    }
                }
                foreach ((AviChunk index, AviChunk movie, AviChunk? firstChild) in oldIndexes)
                {
                    await ReadOldIndexAsync(index, movie, firstChild, token).ConfigureAwait(false);
                }
                foreach (AviTrack track in tracks)
                {
                    if (!track.IndexPackets) { continue; }
                    bool durationKnown = track.Stream.Kind == MediaKind.Video || track.SampleSize > 0;
                    bool truncated = durationKnown && track.Time - track.Start < track.DeclaredDuration.Value;
                    if (track.Packets.Count == 0 || truncated)
                    {
                        if (track.Time != track.Start || track.Packets.Count != 0) { track.RestartIndex(allocator); }
                        track.RebuiltFromMovie = true;
                    }
                }
                scanPositions = movies.Select(movie => movie.Data + 4).ToArray();
                indexesPrepared = true;
            }
            catch
            {
                foreach (AviTrack track in tracks) { track.RestartIndex(allocator); }
                throw;
            }
        }

        private async ValueTask ScanMissingAsync(int? video, MediaTimeRange? interval, CancellationToken token)
        {
            if (scanPositions is not long[] positions) { throw new InvalidOperationException("AVI packet scanning is not initialized."); }
            if (!tracks.Any(static track => track.RebuiltFromMovie))
            {
                addressesReady = true;
                return;
            }
            Func<bool>? stop = video is int selected && interval is MediaTimeRange target
                ? () => new MediaTimestamp(Track(selected).Time, Track(selected).Stream.TimeBase).CompareTo(target.End) >= 0
                : null;
            for (int index = 0; index < movies.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                long position = positions[index];
                if (position >= movies[index].End) { continue; }
                (long next, bool stopped) = await ScanMovieAsync(position, movies[index].End, 0, token, stop).ConfigureAwait(false);
                positions[index] = next;
                if (stopped) { break; }
            }
            if (positions.Length != 0 && positions[^1] >= movies[^1].End &&
                movies.Select((movie, index) => positions[index] >= movie.End).All(static complete => complete))
            {
                addressesReady = true;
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

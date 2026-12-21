// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Containers.Avi
{
    internal class AviCueIndex(AviReader directory, AviTrack track) : IContainerCueIndex
    {
        private bool disposed;

        public IReadOnlyList<EncodedStreamInfo> Streams => directory.Streams;
        public int VideoStreamIndex { get; } = track.Stream.StreamIndex;
        public int Count { get; } = GetCount(track);
        public MediaTimestamp End { get; } = new(checked(track.Start + track.DeclaredDuration.Value), track.Stream.TimeBase);

        public MediaTimestamp GetTime(int cue)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(cue);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(cue, Count);
            return new(checked(track.Start + cue), track.Stream.TimeBase);
        }

        public async ValueTask<ContainerCueWindow> OpenWindowAsync(int first, int exclusive,
            CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(first);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(exclusive, first);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(exclusive, Count);
            MediaTimestamp start = GetTime(first);
            MediaTimestamp end = exclusive == Count ? End : GetTime(exclusive);
            IIndexedPacketTimingReader reader = await directory.OpenIndexedViewAsync(VideoStreamIndex,
                new(start, end), cancellationToken, includeOtherTracks: true).ConfigureAwait(false);
            bool transferred = false;
            try
            {
                int count = checked((int)reader.GetPacketCount(VideoStreamIndex));
                int localFirst = FindFirst(reader, VideoStreamIndex, start, count, cancellationToken);
                int localExclusive = exclusive == Count ? count : FindFirst(reader, VideoStreamIndex, end, count, cancellationToken);
                if (localExclusive <= localFirst)
                {
                    throw new InvalidDataException("The AVI packet scan did not cover the requested cue range.");
                }
                transferred = true;
                return new(reader, localFirst, localExclusive - localFirst);
            }
            finally
            {
                if (!transferred) { await reader.DisposeAsync().ConfigureAwait(false); }
            }
        }

        public ValueTask DisposeAsync()
        {
            disposed = true;
            return directory.DisposeAsync();
        }

        private static int GetCount(AviTrack track)
        {
            if (!track.HasPresentationSlots || track.DeclaredDuration.Value <= 0 || track.DeclaredDuration.Value > int.MaxValue)
            {
                throw new CueIndexUnavailableException("AVI does not declare a linear video cue clock.");
            }
            return checked((int)track.DeclaredDuration.Value);
        }

        private static int FindFirst(IIndexedPacketTimingReader reader, int streamIndex, MediaTimestamp time, int count,
            CancellationToken cancellationToken)
        {
            int low = 0;
            int high = count;
            while (low < high)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int middle = low + (high - low) / 2;
                MediaTimestamp current = reader.GetPacketTiming(streamIndex, middle, cancellationToken).PresentationTime
                    ?? throw new InvalidDataException("The AVI video packet has no presentation timestamp.");
                if (current.CompareTo(time) < 0) { low = middle + 1; }
                else { high = middle; }
            }
            return low;
        }
    }
}

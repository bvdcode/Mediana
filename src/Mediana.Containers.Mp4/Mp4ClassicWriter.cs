// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Containers.Mp4
{
    internal class Mp4ClassicWriter : IContainerWriter, IContainerAudioTrimWriter, IContainerTrackLanguageWriter, IContainerPresentationWriter
    {
        private readonly Stream destination;
        private readonly MediaBufferAllocator allocator;
        private readonly Dictionary<int, Mp4ClassicTrack> tracks;
        private readonly FileStream payload;
        private readonly bool quickTime;
        private long? movieOrigin;
        private bool finished;
        private int busy;

        internal Mp4ClassicWriter(Stream destination, Mp4TrackDefinition[] definitions, MediaBufferAllocator allocator, bool quickTime = false)
        {
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(allocator);
            if (!destination.CanWrite) { throw new ArgumentException("The MP4 destination must be writable.", nameof(destination)); }
            if (definitions.Length == 0) { throw new ArgumentException("Select at least one MP4 track.", nameof(definitions)); }
            this.destination = destination;
            this.allocator = allocator;
            this.quickTime = quickTime;
            tracks = definitions.ToDictionary(track => track.Stream.StreamIndex, track => new Mp4ClassicTrack(track));
            FileStreamOptions storage = new()
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                BufferSize = 65536,
                Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose | FileOptions.SequentialScan
            };
            if (!OperatingSystem.IsWindows()) { storage.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite; }
            payload = new(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), storage);
        }

        public void SetPresentationOrigin(MediaTimestamp origin) =>
            movieOrigin = origin.Rescale(Mp4ClassicHeader.MovieClock, TimestampRounding.NearestEven).Value;

        public void SetPresentationRange(int streamIndex, MediaTimeRange range) =>
            tracks[streamIndex].SetPresentationRange(range);

        public void SetTrackLanguage(int streamIndex, string language) => tracks[streamIndex].Language = language;

        public void SetAudioTrim(int streamIndex, int primingSamples, int paddingSamples) =>
            tracks[streamIndex].SetTrim(primingSamples, paddingSamples);

        public async ValueTask WritePacketAsync(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            cancellationToken.ThrowIfCancellationRequested();
            if (!tracks.TryGetValue(packet.StreamIndex, out Mp4ClassicTrack? track)) { throw new InvalidDataException("Unknown MP4 track."); }
            Mp4VideoTrackDefinition.ValidatePacket(track.Definition, packet);
            Enter();
            try
            {
                EnsureWritable();
                finished = true;
                track.Add(packet, payload.Position);
                await payload.WriteAsync(packet.Data, cancellationToken).ConfigureAwait(false);
                finished = false;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public async ValueTask CompleteAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureWritable();
                finished = true;
                await WriteFileAsync(cancellationToken).ConfigureAwait(false);
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private async ValueTask WriteFileAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Mp4ClassicTrack[] selected = tracks.Values.ToArray();
            if (selected.Any(track => track.SampleCount == 0)) { throw new InvalidDataException("An MP4 track contains no samples."); }
            Mp4BoxWriter measure = new(default);
            Mp4ClassicHeader.Write(measure, selected, 0, payload.Position, quickTime, cancellationToken, movieOrigin);
            using WritableMediaBuffer header = allocator.Allocate(measure.Position);
            Mp4ClassicHeader.Write(new(header.Memory), selected, header.Memory.Length, payload.Position, quickTime, cancellationToken, movieOrigin);
            await destination.WriteAsync(header.Memory, cancellationToken).ConfigureAwait(false);
            payload.Position = 0;
            await payload.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                finished = true;
                await payload.DisposeAsync().ConfigureAwait(false);
                GC.SuppressFinalize(this);
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            { throw new InvalidOperationException("MP4 writer operations must not overlap."); }
        }

        private void EnsureWritable()
        {
            if (finished) { throw new InvalidOperationException("MP4 output is already finalized or aborted."); }
        }
    }
}

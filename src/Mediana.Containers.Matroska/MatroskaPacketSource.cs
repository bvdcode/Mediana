// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    /// <summary>Reads owned packets in physical order or by track index. Borrows the source and completed index.
    /// Operations and disposal cannot overlap.</summary>
    internal partial class MatroskaPacketSource : IDisposable
    {
        private readonly IRandomAccessByteSource source;
        private readonly MediaBufferAllocator allocator;
        private readonly MatroskaPacketIndex index;
        private readonly MatroskaTrack[] tracks;
        private readonly MatroskaCodecConfiguration[] configurations;
        private readonly MatroskaTrackClock[] clocks;
        private readonly MediaDuration?[] framePeriods;
        private readonly MatroskaMetadataLimits metadataLimits;
        private readonly int maximumSizeWidth;
        private readonly int maximumFrameBytes;
        private readonly bool allowImplicitWebmAdditions;
        private readonly Action<string>? warningHandler;
        private MatroskaBlockAdditionsReader? additionsReader;
        private HashSet<int>? ituT35Warnings;
        private int nextBlock;
        private int nextFrame;
        private int busy;
        private bool disposed;

        public MatroskaPacketSource(IRandomAccessByteSource source, MediaBufferAllocator allocator, MatroskaPacketIndex index,
            IReadOnlyList<MatroskaTrack> tracks, IReadOnlyList<MatroskaCodecConfiguration> configurations,
            ulong timestampScale, MatroskaIndexOptions options, MatroskaMetadataLimits? metadataLimits = null,
            int maximumSizeWidth = 8, string documentType = "matroska")
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentNullException.ThrowIfNull(index);
            ArgumentNullException.ThrowIfNull(tracks);
            ArgumentNullException.ThrowIfNull(configurations);
            ArgumentOutOfRangeException.ThrowIfZero(timestampScale);
            options.Validate();
            if (tracks.Count != index.TrackCount || configurations.Count != tracks.Count)
            {
                throw new ArgumentException("The Matroska tracks, configurations and packet index must have the same declaration order.", nameof(configurations));
            }
            this.source = source;
            this.allocator = allocator;
            this.index = index;
            this.metadataLimits = metadataLimits ?? new(int.MaxValue, int.MaxValue, int.MaxValue);
            this.maximumSizeWidth = maximumSizeWidth;
            maximumFrameBytes = options.MaximumFrameBytes;
            allowImplicitWebmAdditions = documentType == "webm" && options.ValidationMode.AllowsRecovery();
            warningHandler = options.WarningHandler;
            this.tracks = tracks.ToArray();
            this.configurations = configurations.ToArray();
            clocks = new MatroskaTrackClock[tracks.Count];
            framePeriods = new MediaDuration?[tracks.Count];
            for (int stream = 0; stream < tracks.Count; stream++)
            {
                if (configurations[stream].Stream.StreamIndex != stream)
                {
                    throw new ArgumentException("Matroska stream indices must follow track declaration order.", nameof(configurations));
                }
                clocks[stream] = new(timestampScale, tracks[stream].Timing);
                MediaDuration? period = configurations[stream].FrameDuration;
                if (period is null && tracks[stream].Timing.DefaultDurationNanoseconds is ulong nanoseconds)
                {
                    if (nanoseconds > long.MaxValue)
                    {
                        throw new NotSupportedException("The Matroska default frame duration exceeds the supported nanosecond range.");
                    }
                    period = new((long)nanoseconds, MatroskaTrackClock.TimeBase);
                }
                framePeriods[stream] = period;
            }
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken token = default)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                token.ThrowIfCancellationRequested();
                if (nextBlock == index.BlockCount)
                {
                    return null;
                }
                MediaPacket packet = await ReadAsync(new(nextBlock, nextFrame), token).ConfigureAwait(false);
                nextFrame++;
                if (nextFrame == index.GetBlock(nextBlock).FrameCount)
                {
                    nextBlock++;
                    nextFrame = 0;
                }
                return packet;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public async ValueTask<MediaPacket> ReadPacketAtAsync(int streamIndex, long packetIndex, CancellationToken token = default)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                token.ThrowIfCancellationRequested();
                return await ReadAsync(index.Locate(streamIndex, packetIndex), token, packetIndex).ConfigureAwait(false);
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private async ValueTask<MediaPacket> ReadAsync(MatroskaPacketAddress address, CancellationToken token, long? packetIndex = null)
        {
            MatroskaIndexedBlock block = index.GetBlock(address.BlockIndex);
            MatroskaCodecConfiguration configuration = configurations[block.StreamIndex];
            MatroskaBlockExtensions? extra = index.GetExtensions(block);
            if (UnsupportedPacketSemantics(block, extra) is string reason)
            {
                throw new NotSupportedException(reason);
            }
            MatroskaFrameRange frame = index.GetFrame(block, address.FrameIndex);
            if (audioTiming?.HasStream(block.StreamIndex) == true)
            {
                packetIndex ??= index.GetPacketIndex(address);
            }
            MatroskaPacketTiming timing = GetTiming(address, packetIndex);
            using WritableMediaBuffer writable = allocator.AllocateForOverwrite(Math.Max(1, frame.Length));
            await source.ReadExactlyAtAsync(frame.Offset, writable.Memory[..frame.Length], token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            configuration.ValidatePacket(writable.Memory.Span[..frame.Length]);
            if (configuration.FrameDuration is null && audioTiming?.HasStream(block.StreamIndex) == true)
            {
                audioTiming.ValidatePacket(block.StreamIndex, packetIndex!.Value,
                    writable.Memory.Span[..frame.Length], tracks[block.StreamIndex]);
            }
            using MediaPacketSideData? padding = extra?.DiscardPaddingNanoseconds is not (null or 0)
                ? CreateAudioPadding(packetIndex, block.StreamIndex) : null;
            if (address.FrameIndex == 0 && extra?.BlockAdditions is EbmlElement additions)
            {
                return await ReadWithAdditionsAsync(block.StreamIndex, writable, frame.Length, timing, additions, padding, token).ConfigureAwait(false);
            }
            return new(block.StreamIndex, writable, frame.Length, timing.PresentationTime, timing.IsKeyFrame,
                duration: timing.Duration, sideData: padding is null ? null : [padding])
            {
                StoredPresentationNanoseconds = timing.StoredPresentationNanoseconds
            };
        }

        private MediaPacketSideData? CreateAudioPadding(long? packetIndex, int streamIndex)
        {
            if (configurations[streamIndex].Stream.Format != StreamFormats.Mp3 ||
                packetIndex is not long packet || audioTiming?.Get(streamIndex, packet) is not MatroskaAudioFrameTiming audio ||
                audio.DiscardedSamples == 0)
            {
                return null;
            }
            return new AudioPacketPadding(audio.DiscardedSamples).CreateSideData(allocator);
        }

        private async ValueTask<MediaPacket> ReadWithAdditionsAsync(int streamIndex, WritableMediaBuffer payload, int length,
            MatroskaPacketTiming timing, EbmlElement additions, MediaPacketSideData? padding, CancellationToken token)
        {
            additionsReader ??= new(source, allocator, maximumFrameBytes, metadataLimits, maximumSizeWidth);
            List<MediaPacketSideData> sideData = [];
            bool succeeded = false;
            try
            {
                MatroskaTrack track = tracks[streamIndex];
                bool allowImplicitItuT35 = allowImplicitWebmAdditions && track.CodecId == "V_VP9" && track.MaximumBlockAdditionId == 0;
                bool recoveredItuT35 = await additionsReader.ReadAsync(additions, index.GetBlockAdditionLimit(streamIndex),
                    track.Video?.AlphaMode == 1, allowImplicitItuT35, sideData, token).ConfigureAwait(false);
                if (recoveredItuT35 && warningHandler is not null && ituT35Warnings?.Contains(streamIndex) != true)
                {
                    warningHandler($"Accepted WebM ITU-T T.35 BlockAddID 4 on track {track.Number} without a positive MaxBlockAdditionID.");
                    (ituT35Warnings ??= []).Add(streamIndex);
                }
                if (padding is not null)
                {
                    sideData.Add(padding.Retain());
                }
                MediaPacket packet = new(streamIndex, payload, length, timing.PresentationTime, timing.IsKeyFrame,
                    duration: timing.Duration, sideData: sideData)
                {
                    StoredPresentationNanoseconds = timing.StoredPresentationNanoseconds
                };
                succeeded = true;
                return packet;
            }
            finally
            {
                foreach (MediaPacketSideData item in sideData)
                {
                    item.Dispose();
                }
                if (!succeeded)
                {
                    additionsReader.Dispose();
                    additionsReader = null;
                }
            }
        }

        private string? UnsupportedPacketSemantics(MatroskaIndexedBlock block, MatroskaBlockExtensions? extra)
        {
            EncodedStreamInfo stream = configurations[block.StreamIndex].Stream;
            if (((block.Flags & 8) != 0 && stream.CodecId is not ("vp8" or "vp9")) || extra?.CodecState is not null)
            {
                return "Matroska invisible frames and codec state require additional packet semantics.";
            }
            if (extra?.DiscardPaddingNanoseconds is long padding && padding != 0 &&
                !MatroskaAudioPacketSamples.SupportsPadding(stream.Format, padding))
            {
                return "The Matroska packet uses an unsupported discard padding mode.";
            }
            return null;
        }

        public ContainerPacketTiming GetPacketTiming(int streamIndex, long packetIndex, CancellationToken token)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                token.ThrowIfCancellationRequested();
                MatroskaPacketTiming timing = GetTiming(index.Locate(streamIndex, packetIndex), packetIndex);
                return new(timing.PresentationTime, null, timing.Duration, timing.IsKeyFrame);
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public ContainerSeekPoint? FindSeekPoint(int streamIndex, MediaTimestamp target, long beforePacketIndex,
            CancellationToken token = default)
        {
            target.TimeBase.Validate();
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                token.ThrowIfCancellationRequested();
                long count = index.GetPacketCount(streamIndex);
                ArgumentOutOfRangeException.ThrowIfNegative(beforePacketIndex);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(beforePacketIndex, count);
                long position = beforePacketIndex - 1;
                while (position >= 0)
                {
                    token.ThrowIfCancellationRequested();
                    MatroskaPacketAddress address = index.Locate(streamIndex, position);
                    MatroskaIndexedBlock block = index.GetBlock(address.BlockIndex);
                    bool sync = audioTiming?.HasStream(streamIndex) == true ||
                        (block.IsSimpleBlock ? (block.Flags & 0x80) != 0 : !block.HasReferences);
                    long firstPacket = position - address.FrameIndex;
                    if (!sync && firstPacket != 0)
                    {
                        position = firstPacket - 1;
                        continue;
                    }
                    for (int frame = address.FrameIndex; frame >= 0; frame--, position--)
                    {
                        token.ThrowIfCancellationRequested();
                        if (!sync && position != 0)
                        {
                            continue;
                        }
                        MatroskaPacketTiming timing = GetTiming(new(address.BlockIndex, frame), position);
                        if ((timing.IsKeyFrame || position == 0) && timing.PresentationTime is MediaTimestamp pts && (position == 0 || pts.CompareTo(target) <= 0))
                        {
                            return new(streamIndex, position, pts);
                        }
                    }
                }
                return null;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private MatroskaPacketTiming GetTiming(MatroskaPacketAddress address, long? packetIndex)
        {
            MatroskaIndexedBlock block = index.GetBlock(address.BlockIndex);
            MatroskaBlockExtensions? extra = index.GetExtensions(block);
            MatroskaTrackClock clock = clocks[block.StreamIndex];
            MatroskaAudioFrameTiming? audio = packetIndex is long packet ? audioTiming?.Get(block.StreamIndex, packet) : null;
            MediaDuration? period = framePeriods[block.StreamIndex];
            MediaTimestamp? pts = null;
            if (address.FrameIndex == 0)
            {
                pts = clock.GetPresentationTime(index.GetClusterTimestamp(block.ClusterIndex), block.RelativeTimestamp);
            }
            else if (audio is MatroskaAudioFrameTiming known)
            {
                pts = clock.GetPresentationTime(index.GetClusterTimestamp(block.ClusterIndex), block.RelativeTimestamp,
                    new(known.PrecedingSamples, new(1, known.SampleRate)));
            }
            else if (period is MediaDuration step)
            {
                if (step.Value > long.MaxValue / address.FrameIndex)
                {
                    throw new NotSupportedException("The Matroska contiguous frame offset exceeds the supported duration range.");
                }
                MediaDuration offset = new(step.Value * address.FrameIndex, step.TimeBase);
                pts = clock.GetPresentationTime(index.GetClusterTimestamp(block.ClusterIndex), block.RelativeTimestamp, offset);
            }
            MediaDuration? duration = block.FrameCount == 1 && extra?.DurationTicks is ulong ticks ? clock.GetTrackDuration(ticks) : period;
            long? stored = pts?.Value;
            if (presentation is not null && presentation.HasRecoveredCadence(block.StreamIndex))
            {
                pts = presentation.GetCadenceTime(block.StreamIndex, packetIndex ?? index.GetPacketIndex(address));
            }
            if (audio is MatroskaAudioFrameTiming exact)
            {
                if (exact.PresentationTime.TimeBase != default)
                {
                    pts = exact.PresentationTime;
                }
                bool packetPadding = configurations[block.StreamIndex].Stream.Format == StreamFormats.Mp3 &&
                    extra?.DiscardPaddingNanoseconds is not (null or 0);
                duration = new(packetPadding ? exact.Samples : exact.PresentedSamples, new(1, exact.SampleRate));
                if (extra?.DurationTicks is ulong declared && exact.IsFinalFrameSetInBlock &&
                    !MatroskaAudioPacketSamples.HasNativeSampleCounts(configurations[block.StreamIndex].Stream.Format) &&
                    !packetPadding)
                {
                    MediaDuration whole = clock.GetTrackDuration(declared);
                    MediaTimestamp start = new(exact.PrecedingSamples, new(1, exact.SampleRate));
                    MediaTimestamp finish = new(whole.Value, whole.TimeBase);
                    if (finish.CompareTo(start) < 0)
                    { throw new InvalidDataException("The Matroska BlockDuration ends before its last laced audio frame."); }
                    duration = exact.PrecedingSamples == 0 ? whole :
                        new MediaTimeRange(start.ReduceClock(), finish.ReduceClock()).Duration;
                }
            }
            bool keyFrame = audio is MatroskaAudioFrameTiming indexedAudio && configurations[block.StreamIndex].FrameDuration is null ? !indexedAudio.IsDependent :
                block.IsSimpleBlock ? (block.Flags & 0x80) != 0 : !block.HasReferences;
            return new(pts, duration, keyFrame, stored);
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent Matroska packet operations are not supported.");
            }
        }

        public void Dispose()
        {
            Enter();
            try
            {
                disposed = true;
                additionsReader?.Dispose();
                presentation?.Dispose();
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
            GC.SuppressFinalize(this);
        }
    }
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Execution
{
    /// <summary>A selected-stream cursor that borrows an indexed reader and preserves its original cursors.</summary>
    internal class IndexedPacketReader : IContainerReader
    {
        private readonly IIndexedContainerReader source;
        private readonly IIndexedPresentationTimingReader? presentationTiming;
        private readonly IIndexedDecodeTimingReader? decodeTiming;
        private readonly int streamIndex;
        private readonly SemaphoreSlim? gate;
        private long position;

        public IndexedPacketReader(IIndexedContainerReader source, int streamIndex, SemaphoreSlim? gate = null,
            bool usePresentationTiming = true, bool useDecodeTiming = false)
        {
            this.source = source;
            presentationTiming = usePresentationTiming ? source as IIndexedPresentationTimingReader : null;
            decodeTiming = useDecodeTiming ? source as IIndexedDecodeTimingReader : null;
            this.streamIndex = streamIndex;
            this.gate = gate;
            Count = source.GetPacketCount(streamIndex);
            if (Count < 0)
            {
                throw new InvalidDataException("An indexed container returned a negative packet count.");
            }
        }

        public ContainerInfo Info => source.Info;
        public long Count { get; }
        public long NextPacketIndex => position;
        public bool HasPresentationTiming => presentationTiming is not null;
        public bool SupportsPreroll => source is IIndexedPrerollReader;
        public IReadOnlyList<EncodedStreamInfo> Streams => source.Streams;

        public ContainerSeekPoint? FindSeekPoint(MediaTimestamp target, long beforePacketIndex, CancellationToken cancellationToken) =>
            source.FindSeekPoint(streamIndex, target, beforePacketIndex, cancellationToken);

        public MediaTimestamp? FindPacketTimeAtOrAfter(MediaTimestamp start, CancellationToken token) =>
            (source as IIndexedPresentationSearch)?.FindPacketTimeAtOrAfter(streamIndex, start, token);

        private IIndexedPrerollReader Preroll => source as IIndexedPrerollReader
            ?? throw new NotSupportedException("The indexed reader does not provide codec preroll positioning.");

        public ContainerSeekPoint? FindPrerollOutput(MediaTimestamp target, CancellationToken cancellationToken) =>
            Preroll.FindPrerollOutput(streamIndex, target, Count, cancellationToken);

        public ContainerSeekPoint GetPrerollStart(long outputPacketIndex, int minimumPrecedingPackets,
            CancellationToken cancellationToken) => Preroll.GetPrerollStart(streamIndex, outputPacketIndex, minimumPrecedingPackets, cancellationToken);

        public async ValueTask<MediaPacket> ReadPacketAtAsync(long packetIndex, CancellationToken cancellationToken)
        {
            if (gate is not null)
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            try
            {
                MediaDuration? duration = presentationTiming?.GetPresentationDuration(streamIndex, packetIndex, cancellationToken);
                MediaTimestamp? decodeTime = decodeTiming?.GetDecodeTime(streamIndex, packetIndex, cancellationToken);
                MediaPacket packet = await source.ReadPacketAtAsync(streamIndex, packetIndex, cancellationToken).ConfigureAwait(false);
                if (packet.DecodeTime is null && decodeTime is MediaTimestamp time)
                {
                    using (packet)
                    {
                        return packet.RetainWithTiming(packet.PresentationTime, time, duration ?? packet.Duration);
                    }
                }
                return presentationTiming is null ? packet : PacketPresentationTiming.Apply(packet, duration);
            }
            finally
            {
                gate?.Release();
            }
        }

        public async ValueTask<bool> ConfirmsOpeningOrderAsync(MediaTimestamp start, int depth, CancellationToken token)
        {
            if (source is not IIndexedPacketTimingReader timing || Count - position < depth)
            {
                return false;
            }
            if (gate is not null)
            {
                await gate.WaitAsync(token).ConfigureAwait(false);
            }
            try
            {
                IIndexedVideoPresentationReader? pictures = source as IIndexedVideoPresentationReader;
                if (pictures is not null && (pictures.GetPresentationUnitCount(streamIndex) != Count ||
                    !MatchesPicture(pictures, position - 1, start, token)))
                {
                    return false;
                }
                // A second sync picture could discard pending output before normal reordering releases it.
                for (int offset = 0; offset < depth; offset++)
                {
                    long index = position + offset;
                    ContainerPacketTiming next = timing.GetPacketTiming(streamIndex, index, token);
                    if (next.IsKeyFrame is not false || next.PresentationTime is not MediaTimestamp timestamp ||
                        timestamp.CompareTo(start) <= 0 || next.Duration is not { Value: > 0 })
                    {
                        return false;
                    }
                    if (pictures is not null && !MatchesPicture(pictures, index, timestamp, token))
                    {
                        return false;
                    }
                }
                return true;
            }
            finally
            {
                gate?.Release();
            }
        }

        private bool MatchesPicture(IIndexedVideoPresentationReader pictures, long index, MediaTimestamp timestamp, CancellationToken token)
        {
            ContainerVideoPresentationUnit unit = pictures.GetPresentationUnit(streamIndex, index, token);
            return unit.PacketIndex == index && unit.OutputOrdinal == 0 && unit.PresentationTime == timestamp;
        }

        public void Reposition(long nextPacketIndex)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(nextPacketIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(nextPacketIndex, Count);
            position = nextPacketIndex;
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (position == Count)
            {
                return null;
            }
            MediaPacket packet = await ReadPacketAtAsync(position, cancellationToken).ConfigureAwait(false);
            position++;
            return packet;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

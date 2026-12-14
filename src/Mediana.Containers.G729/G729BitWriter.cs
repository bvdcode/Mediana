// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Containers.G729
{
    internal class G729BitWriter(Stream destination, int streamIndex, MediaBufferAllocator allocator) : IContainerWriter
    {
        private const int FramesPerWrite = 32;
        private WritableMediaBuffer? scratch;
        private MediaTimestamp? origin;
        private long writtenSamples;
        private int busy;
        private bool completed;
        private bool disposed;
        private bool faulted;

        public async ValueTask WritePacketAsync(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            Enter();
            bool succeeded = false;
            try
            {
                RequireActive();
                ArgumentNullException.ThrowIfNull(packet);
                cancellationToken.ThrowIfCancellationRequested();
                if (packet.StreamIndex != streamIndex || packet.Data.IsEmpty)
                {
                    throw new InvalidDataException("The G.729 packet is empty or belongs to another stream.");
                }

                int frames = G729Speech.GetFrameCount(packet.Data.Length);
                int samples = checked(frames * G729Speech.SamplesPerFrame);
                CheckTiming(packet, samples);
                long end = checked(writtenSamples + samples);
                scratch ??= allocator.Allocate(FramesPerWrite * G729Serial.BytesPerFrame);
                for (int offset = 0; offset < frames; offset += FramesPerWrite)
                {
                    int count = Math.Min(FramesPerWrite, frames - offset);
                    FillRecords(packet.Data.Span[(offset * G729Speech.BytesPerFrame)..], scratch.Span, count);
                    await destination.WriteAsync(scratch.Memory[..(count * G729Serial.BytesPerFrame)], cancellationToken).ConfigureAwait(false);
                }
                writtenSamples = end;
                succeeded = true;
            }
            finally
            {
                faulted |= !succeeded;
                Volatile.Write(ref busy, 0);
            }
        }

        public ValueTask CompleteAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                RequireActive();
                cancellationToken.ThrowIfCancellationRequested();
                if (writtenSamples == 0)
                {
                    throw new InvalidDataException("A G.729 BIT stream requires at least one frame.");
                }
                completed = true;
                return ValueTask.CompletedTask;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                disposed = true;
                scratch?.Dispose();
                scratch = null;
                return ValueTask.CompletedTask;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
                GC.SuppressFinalize(this);
            }
        }

        private static void FillRecords(ReadOnlySpan<byte> input, Span<byte> output, int count)
        {
            for (int i = 0; i < count; i++)
            {
                G729Serial.WriteFrame(input.Slice(i * G729Speech.BytesPerFrame, G729Speech.BytesPerFrame),
                    output.Slice(i * G729Serial.BytesPerFrame, G729Serial.BytesPerFrame));
            }
        }

        private void CheckTiming(MediaPacket packet, int samples)
        {
            TimeBase clock = G729Speech.SampleClock;
            if ((packet.Duration is MediaDuration duration && new MediaTimestamp(duration.Value, duration.TimeBase) != new MediaTimestamp(samples, clock)) ||
                (packet.PresentationTime is MediaTimestamp pts && packet.DecodeTime is MediaTimestamp dts && pts != dts))
            {
                throw new InvalidDataException("G.729 BIT timestamps must describe complete speech frames in order.");
            }
            if ((packet.PresentationTime ?? packet.DecodeTime) is MediaTimestamp timestamp)
            {
                TimeBase exactClock = TimeBase.Common(timestamp.ReduceClock().TimeBase, clock);
                MediaTimestamp aligned = timestamp.Rescale(exactClock, TimestampRounding.TowardZero);
                int sampleTicks = exactClock.Denominator / G729Speech.SampleRate;
                MediaTimestamp candidate = new(checked(aligned.Value - writtenSamples * sampleTicks), exactClock);
                if (origin is MediaTimestamp first && first != candidate)
                {
                    throw new InvalidDataException("G.729 BIT output requires continuous sample-exact packet times.");
                }
                origin ??= candidate;
            }
        }

        private void RequireActive()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (completed || faulted)
            {
                throw new InvalidOperationException("The G.729 BIT writer is no longer active.");
            }
        }

        private void Enter()
        {
            if (Interlocked.Exchange(ref busy, 1) != 0)
            {
                throw new InvalidOperationException("Concurrent G.729 BIT writer operations are unsupported.");
            }
        }
    }
}

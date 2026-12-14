// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Containers.G729
{
    internal class G729BitReader : IContainerReader
    {
        private const int FileFramesPerPacket = 32;
        private readonly IByteSource source;
        private readonly long? totalSamples;
        private readonly MediaBufferAllocator allocator;
        private MediaBuffer? first;
        private long position;
        private int busy;
        private bool ended;
        private bool faulted;
        private bool disposed;

        private G729BitReader(IByteSource source, MediaBufferAllocator allocator, MediaBuffer firstFrame, long? samples)
        {
            this.source = source;
            this.allocator = allocator;
            totalSamples = samples;
            MediaDuration? duration = samples is long count ? new(count, G729Speech.SampleClock) : null;
            Info = new ContainerInfo("g729-bit", duration);
            Streams = Array.AsReadOnly(new[]
            {
                new EncodedStreamInfo(0, MediaKind.Audio, G729Speech.CodecId, StreamFormats.G729Serial, G729Speech.SampleClock,
                    codedDuration: duration)
            });
            first = firstFrame.Retain();
        }

        public ContainerInfo Info { get; }
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }

        internal static async ValueTask<G729BitReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            long? samples = null;
            if (source.Length is long bytes)
            {
                if (bytes < G729Serial.BytesPerFrame || bytes % G729Serial.BytesPerFrame != 0)
                {
                    throw new InvalidDataException("The G.729 BIT stream does not contain a whole number of speech frames.");
                }
                samples = bytes / G729Serial.BytesPerFrame * G729Speech.SamplesPerFrame;
            }
            using MediaBuffer header = await ReadFramesAsync(source, allocator, 1, samples is not null, token).ConfigureAwait(false)
                ?? throw new InvalidDataException("The G.729 BIT stream has no speech frame.");
            if (!G729Serial.IsFrame(header.Memory.Span))
            {
                throw new InvalidDataException("The first G.729 BIT frame has invalid serialized bits.");
            }
            return new G729BitReader(source, allocator, header, samples);
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            bool succeeded = false;
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (faulted)
                {
                    throw new InvalidOperationException("The G.729 BIT reader has failed.");
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (ended || position == totalSamples)
                {
                    succeeded = true;
                    return null;
                }
                int frames = totalSamples is long end
                    ? (int)Math.Min(FileFramesPerPacket, (end - position) / G729Speech.SamplesPerFrame) : 1;
                using MediaBuffer? payload = first ?? await ReadFramesAsync(source, allocator, frames,
                    totalSamples is not null, cancellationToken).ConfigureAwait(false);
                first = null;
                if (payload is null)
                {
                    ended = succeeded = true;
                    return null;
                }

                MediaTimestamp timestamp = new(position, G729Speech.SampleClock);
                int samples = payload.Memory.Length / G729Serial.BytesPerFrame * G729Speech.SamplesPerFrame;
                MediaDuration duration = new(samples, G729Speech.SampleClock);
                position = checked(position + samples);
                MediaPacket packet = new(0, payload, timestamp, timestamp, duration, isKeyFrame: timestamp.Value == 0);
                succeeded = true;
                return packet;
            }
            finally
            {
                faulted |= !succeeded;
                Volatile.Write(ref busy, 0);
            }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                disposed = true;
                first?.Dispose();
                first = null;
                return ValueTask.CompletedTask;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private static async ValueTask<MediaBuffer?> ReadFramesAsync(IByteSource source, MediaBufferAllocator allocator,
            int frames, bool lengthKnown, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            int totalBytes = frames * G729Serial.BytesPerFrame;
            using WritableMediaBuffer data = allocator.Allocate(totalBytes);
            int bytes = 0;
            if (!lengthKnown)
            {
                bytes = await source.ReadAsync(data.Memory, token).ConfigureAwait(false);
                if (bytes == 0)
                {
                    return null;
                }
                if ((uint)bytes > totalBytes)
                {
                    throw new InvalidDataException("The source returned an invalid G.729 frame length.");
                }
            }
            await source.ReadExactlyAsync(data.Memory[bytes..], token).ConfigureAwait(false);
            for (int offset = 0; offset < totalBytes; offset += G729Serial.BytesPerFrame)
            {
                if (!G729Serial.HasSpeechHeader(data.Span[offset..]))
                {
                    throw new InvalidDataException("The G.729 BIT stream contains an invalid 8 kbps speech frame header.");
                }
            }
            return data.Publish();
        }

        private void Enter()
        {
            if (Interlocked.Exchange(ref busy, 1) != 0)
            {
                throw new InvalidOperationException("Concurrent operations on a G.729 BIT reader are unsupported.");
            }
        }
    }
}

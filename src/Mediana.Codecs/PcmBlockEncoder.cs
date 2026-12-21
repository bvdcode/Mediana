// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Codecs
{
    internal abstract class PcmBlockEncoder(AudioFormat format, int blockSamples, int scratchBytes, EncodedStreamInfo stream,
        MediaBufferAllocator allocator)
        : IMediaEncoder<AudioFrame>
    {
        private readonly int sampleBytes = format.GetBufferSize(1);
        private readonly int blockBytes = format.GetBufferSize(blockSamples);
        private WritableMediaBuffer? workspace;
        private PcmEncoderInput input = new(format, stream.TimeBase);
        private int buffered;
        private long encoded;
        private bool completed;
        private bool faulted;
        private bool disposed;
        private int busy;

        public EncodedStreamInfo Stream => stream;

        public CodecInputStatus TrySend(AudioFrame frame, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureUsable();
                ArgumentNullException.ThrowIfNull(frame);
                cancellationToken.ThrowIfCancellationRequested();
                if (completed) { throw new InvalidOperationException("Audio encoding input is complete."); }
                if (input.HasPending || buffered == blockSamples) { return CodecInputStatus.OutputRequired; }
                if (!input.MatchesFormat(frame.Format))
                {
                    throw new NotSupportedException("The input PCM format changed.");
                }
                if (frame.Timestamp is not MediaTimestamp timestamp)
                {
                    throw new InvalidDataException("Audio encoding input requires sample-exact timestamps.");
                }
                input.Accept(frame, timestamp, "Audio encoding input timestamps must be contiguous on the sample clock.");
                return CodecInputStatus.Accepted;
            }
            finally { Exit(); }
        }

        public CodecOutput<MediaPacket> Receive(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureUsable();
                cancellationToken.ThrowIfCancellationRequested();
                if (!input.HasPending && buffered == 0)
                {
                    return completed ? CodecOutput<MediaPacket>.EndOfStream : CodecOutput<MediaPacket>.InputRequired;
                }
                workspace ??= allocator.Allocate(checked(blockBytes + scratchBytes));
                Span<byte> storage = workspace.Span;
                if (input.HasPending && buffered != blockSamples)
                {
                    int remaining = input.RemainingSamples;
                    if (buffered == 0 && remaining >= blockSamples)
                    {
                        MediaPacket packet = Encode(input.GetSamples(blockSamples), blockSamples, storage[blockBytes..], cancellationToken);
                        Consume(blockSamples, packet);
                        return CodecOutput<MediaPacket>.Available(packet);
                    }
                    int copy = Math.Min(blockSamples - buffered, remaining);
                    input.GetSamples(copy).CopyTo(storage[(buffered * sampleBytes)..]);
                    buffered += copy;
                    Consume(copy);
                }
                if (buffered != blockSamples && !(completed && !input.HasPending))
                {
                    return CodecOutput<MediaPacket>.InputRequired;
                }
                MediaPacket output = Encode(storage[..(buffered * sampleBytes)], buffered, storage[blockBytes..], cancellationToken);
                buffered = 0;
                return CodecOutput<MediaPacket>.Available(output);
            }
            finally { Exit(); }
        }

        private MediaPacket Encode(ReadOnlySpan<byte> pcm, int count, Span<byte> scratch, CancellationToken token)
        {
            long next = checked(encoded + count);
            MediaTimestamp timestamp = new(checked(input.Origin!.Value + encoded * input.SampleTicks), stream.TimeBase);
            MediaDuration duration = new(checked(count * input.SampleTicks), stream.TimeBase);
            int capacity = MaximumPacketBytes(count);
            using WritableMediaBuffer storage = allocator.Allocate(capacity);
            int length = WritePacket(pcm, count, encoded, scratch, storage.Span, token);
            token.ThrowIfCancellationRequested();
            using MediaBuffer data = storage.Publish();
            using MediaBuffer accessUnit = data.Slice(0, length);
            MediaPacket packet = new(stream.StreamIndex, accessUnit, timestamp, timestamp, duration, isKeyFrame: true);
            encoded = next;
            return packet;
        }

        protected abstract int MaximumPacketBytes(int samples);

        protected abstract int WritePacket(ReadOnlySpan<byte> pcm, int samples, long firstSample,
            Span<byte> scratch, Span<byte> destination, CancellationToken token);

        private void Consume(int samples, MediaPacket? unpublished = null)
        {
            try { input.Consume(samples); }
            catch (Exception error)
            {
                faulted = true;
                input.Release(ref workspace, error, unpublished);
                throw;
            }
        }

        public void CompleteInput()
        {
            Enter();
            try
            {
                EnsureUsable();
                completed = true;
            }
            finally { Exit(); }
        }

        public void Reset()
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                faulted = true;
                input.Release(ref workspace);
                input.ResetTiming();
                buffered = 0;
                encoded = 0;
                completed = faulted = false;
            }
            finally { Exit(); }
        }

        public void Dispose()
        {
            Enter();
            try
            {
                disposed = true;
                input.Release(ref workspace);
            }
            finally { Exit(); }
        }

        private void EnsureUsable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted)
            {
                throw new InvalidOperationException("The PCM encoder has failed and requires reset or disposal.");
            }
        }

        private void Enter()
        {
            if (Interlocked.Exchange(ref busy, 1) != 0)
            {
                throw new InvalidOperationException("Concurrent PCM encoder operations are not supported.");
            }
        }

        private void Exit() => Volatile.Write(ref busy, 0);
    }
}

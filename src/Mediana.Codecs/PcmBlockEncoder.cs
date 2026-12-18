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
        private readonly int sampleTicks = stream.TimeBase.Denominator / format.SampleRate;
        private readonly int sampleBytes = format.GetBufferSize(1);
        private readonly int blockBytes = format.GetBufferSize(blockSamples);
        private WritableMediaBuffer? workspace;
        private AudioFrame? input;
        private int inputOffset;
        private int buffered;
        private long? origin;
        private long accepted;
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
                if (input is not null || buffered == blockSamples) { return CodecInputStatus.OutputRequired; }
                if (frame.Format.SampleRate != format.SampleRate || frame.Format.SampleFormat != format.SampleFormat ||
                    frame.Format.Layout != format.Layout || !frame.Format.Channels.SequenceEqual(format.Channels))
                {
                    throw new NotSupportedException("The input PCM format changed.");
                }
                if (frame.Timestamp is not MediaTimestamp timestamp)
                {
                    throw new InvalidDataException("Audio encoding input requires sample-exact timestamps.");
                }
                MediaTimestamp start = timestamp.Rescale(stream.TimeBase, TimestampRounding.TowardZero);
                if (start != timestamp || (origin is long first && start.Value != checked(first + accepted * sampleTicks)))
                {
                    throw new InvalidDataException("Audio encoding input timestamps must be contiguous on the sample clock.");
                }
                long next = checked(accepted + frame.SamplesPerChannel);
                input = frame.Retain();
                origin ??= start.Value;
                accepted = next;
                inputOffset = 0;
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
                if (input is null && buffered == 0)
                {
                    return completed ? CodecOutput<MediaPacket>.EndOfStream : CodecOutput<MediaPacket>.InputRequired;
                }
                workspace ??= allocator.Allocate(checked(blockBytes + scratchBytes));
                Span<byte> storage = workspace.Span;
                if (input is AudioFrame frame && buffered != blockSamples)
                {
                    ReadOnlySpan<byte> pcm = frame.GetPlane(0).Span[(inputOffset * sampleBytes)..];
                    int remaining = frame.SamplesPerChannel - inputOffset;
                    if (buffered == 0 && remaining >= blockSamples)
                    {
                        MediaPacket packet = Encode(pcm[..blockBytes], blockSamples, storage[blockBytes..], cancellationToken);
                        Consume(frame, blockSamples, packet);
                        return CodecOutput<MediaPacket>.Available(packet);
                    }
                    int copy = Math.Min(blockSamples - buffered, remaining);
                    pcm[..(copy * sampleBytes)].CopyTo(storage[(buffered * sampleBytes)..]);
                    buffered += copy;
                    Consume(frame, copy);
                }
                if (buffered != blockSamples && !(completed && input is null))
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
            MediaTimestamp timestamp = new(checked(origin!.Value + encoded * sampleTicks), stream.TimeBase);
            MediaDuration duration = new(checked((long)count * sampleTicks), stream.TimeBase);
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

        private void Consume(AudioFrame frame, int samples, MediaPacket? unpublished = null)
        {
            inputOffset += samples;
            if (inputOffset == frame.SamplesPerChannel)
            {
                input = null;
                try { frame.Dispose(); }
                catch (Exception error)
                {
                    faulted = true;
                    AudioEncoderStorage.Release(ref input, ref workspace, error, unpublished);
                    throw;
                }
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
                AudioEncoderStorage.Release(ref input, ref workspace);
                inputOffset = buffered = 0;
                origin = null;
                accepted = encoded = 0;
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
                AudioEncoderStorage.Release(ref input, ref workspace);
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

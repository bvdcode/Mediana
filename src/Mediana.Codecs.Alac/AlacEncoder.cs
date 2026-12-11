// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Alac
{
    internal class AlacEncoder(AudioFormat format, AlacConfiguration config, EncodedStreamInfo stream, MediaBufferAllocator allocator)
        : IMediaEncoder<AudioFrame>
    {
        private readonly int sampleTicks = stream.TimeBase.Denominator / format.SampleRate;
        private readonly int sampleBytes = format.GetBufferSize(1);
        private readonly int blockBytes = format.GetBufferSize(config.FrameLength);
        private WritableMediaBuffer? workspace;
        private AudioFrame? input;
        private int inputOffset;
        private int buffered;
        private long? origin;
        private long accepted;
        private long encoded;
        private bool completed;
        private bool disposed;
        private int busy;

        public EncodedStreamInfo Stream => stream;

        public CodecInputStatus TrySend(AudioFrame frame, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                ArgumentNullException.ThrowIfNull(frame);
                cancellationToken.ThrowIfCancellationRequested();
                if (completed) { throw new InvalidOperationException("ALAC input is complete."); }
                if (input is not null || buffered == config.FrameLength) { return CodecInputStatus.OutputRequired; }
                if (frame.Format.SampleRate != format.SampleRate || frame.Format.SampleFormat != format.SampleFormat ||
                    frame.Format.Layout != format.Layout || !frame.Format.Channels.SequenceEqual(format.Channels))
                {
                    throw new NotSupportedException("The ALAC input PCM format changed.");
                }
                if (frame.Timestamp is not MediaTimestamp timestamp)
                {
                    throw new InvalidDataException("ALAC input requires sample-exact timestamps.");
                }
                MediaTimestamp start = timestamp.Rescale(stream.TimeBase, TimestampRounding.TowardZero);
                if (start != timestamp || (origin is long first && start.Value != checked(first + accepted * sampleTicks)))
                {
                    throw new InvalidDataException("ALAC input timestamps must be contiguous on the sample clock.");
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
                ObjectDisposedException.ThrowIf(disposed, this);
                cancellationToken.ThrowIfCancellationRequested();
                if (input is null && buffered == 0)
                {
                    return completed ? CodecOutput<MediaPacket>.EndOfStream : CodecOutput<MediaPacket>.InputRequired;
                }
                workspace ??= allocator.Allocate(checked(blockBytes + (config.ChannelCount + 1) * config.FrameLength * sizeof(int)));
                Span<byte> storage = workspace.Span;
                if (input is AudioFrame frame && buffered != config.FrameLength)
                {
                    ReadOnlySpan<byte> pcm = frame.GetPlane(0).Span[(inputOffset * sampleBytes)..];
                    int remaining = frame.SamplesPerChannel - inputOffset;
                    if (buffered == 0 && remaining >= config.FrameLength)
                    {
                        MediaPacket packet = Encode(pcm[..blockBytes], config.FrameLength, storage[blockBytes..], cancellationToken);
                        Consume(frame, config.FrameLength);
                        return CodecOutput<MediaPacket>.Available(packet);
                    }
                    int copy = Math.Min(config.FrameLength - buffered, remaining);
                    pcm[..(copy * sampleBytes)].CopyTo(storage[(buffered * sampleBytes)..]);
                    buffered += copy;
                    Consume(frame, copy);
                }
                if (buffered != config.FrameLength && !(completed && input is null))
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
            int capacity = AlacPacketEncoder.MaximumBytes(config, count);
            using WritableMediaBuffer storage = allocator.Allocate(capacity);
            int length = AlacPacketEncoder.Encode(pcm, count, config, MemoryMarshal.Cast<byte, int>(scratch), storage.Span, token);
            token.ThrowIfCancellationRequested();
            using MediaBuffer data = storage.Publish();
            using MediaBuffer accessUnit = data.Slice(0, length);
            MediaPacket packet = new(stream.StreamIndex, accessUnit, timestamp, timestamp, duration, isKeyFrame: true);
            encoded = next;
            return packet;
        }

        private void Consume(AudioFrame frame, int samples)
        {
            inputOffset += samples;
            if (inputOffset == frame.SamplesPerChannel)
            {
                input = null;
                frame.Dispose();
            }
        }

        public void CompleteInput()
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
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
                ReleaseStorage();
                inputOffset = buffered = 0;
                origin = null;
                accepted = encoded = 0;
                completed = false;
            }
            finally { Exit(); }
        }

        public void Dispose()
        {
            Enter();
            try
            {
                disposed = true;
                ReleaseStorage();
            }
            finally { Exit(); }
        }

        private void ReleaseStorage()
        {
            try { input?.Dispose(); }
            finally
            {
                input = null;
                WritableMediaBuffer? storage = workspace;
                workspace = null;
                storage?.Dispose();
            }
        }

        private void Enter()
        {
            if (Interlocked.Exchange(ref busy, 1) != 0)
            {
                throw new InvalidOperationException("Concurrent ALAC encoder operations are not supported.");
            }
        }

        private void Exit() => Volatile.Write(ref busy, 0);
    }
}

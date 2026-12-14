// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.G729
{
    internal class G729AudioEncoder(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        : IMediaEncoder<AudioFrame>, IAudioEncoderTiming
    {
        private const int FrameSamples = G729Speech.SamplesPerFrame;
        private readonly long sampleTicks = stream.TimeBase.Denominator / G729Speech.SampleRate;
        private readonly G729PayloadEncoder codec = new();
        private readonly short[] buffered = new short[FrameSamples];
        private MediaPacket? pending;
        private long? origin;
        private long accepted;
        private long encoded;
        private int bufferedSamples;
        private bool completed;
        private bool drained;
        private bool disposed;
        private bool faulted;

        public EncodedStreamInfo Stream => stream;
        public int PrimingSamples => G729PayloadEncoder.PrimingSamples;
        public int? PaddingSamples => drained ? accepted == 0 ? 0 : (int)(encoded - accepted - PrimingSamples) : null;

        public CodecInputStatus TrySend(AudioFrame frame, CancellationToken cancellationToken = default)
        {
            EnsureUsable();
            ArgumentNullException.ThrowIfNull(frame);
            if (completed)
            {
                throw new InvalidOperationException("G.729 encoding input is complete.");
            }
            if (pending is not null)
            {
                return CodecInputStatus.OutputRequired;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (!G729EncoderFactory.IsSupported(frame.Format) || frame.Timestamp is not MediaTimestamp timestamp)
            {
                throw new NotSupportedException("G.729 input requires 8 kHz mono PCM and a timestamp.");
            }

            MediaTimestamp start = timestamp.Rescale(stream.TimeBase, TimestampRounding.TowardZero);
            if (start != timestamp || (origin is long first && start.Value != checked(first + accepted * sampleTicks)))
            {
                throw new InvalidDataException("G.729 input timestamps must be sample-exact and contiguous.");
            }

            long totalAccepted = checked(accepted + frame.SamplesPerChannel);
            int frames = checked(bufferedSamples + frame.SamplesPerChannel) / FrameSamples;
            bool succeeded = false;
            try
            {
                origin ??= start.Value;
                if (frames == 0)
                {
                    CopyPcm(frame, 0, buffered.AsSpan(bufferedSamples, frame.SamplesPerChannel));
                    bufferedSamples += frame.SamplesPerChannel;
                }
                else
                {
                    using WritableMediaBuffer output = allocator.Allocate(frames * G729Speech.BytesPerFrame);
                    Encode(frame, output.Span, frames, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    pending = Publish(output, frames);
                }
                accepted = totalAccepted;
                succeeded = true;
                return CodecInputStatus.Accepted;
            }
            finally
            {
                faulted |= !succeeded;
            }
        }

        public CodecOutput<MediaPacket> Receive(CancellationToken cancellationToken = default)
        {
            EnsureUsable();
            cancellationToken.ThrowIfCancellationRequested();
            if (pending is MediaPacket packet)
            {
                pending = null;
                return CodecOutput<MediaPacket>.Available(packet);
            }
            if (!completed)
            {
                return CodecOutput<MediaPacket>.InputRequired;
            }
            if (drained || accepted == 0)
            {
                drained = true;
                return CodecOutput<MediaPacket>.EndOfStream;
            }

            int frames = (bufferedSamples + PrimingSamples + FrameSamples - 1) / FrameSamples;
            using WritableMediaBuffer output = allocator.Allocate(frames * G729Speech.BytesPerFrame);
            Span<short> tail = stackalloc short[frames * FrameSamples];
            tail.Clear();
            buffered.AsSpan(0, bufferedSamples).CopyTo(tail);
            bool succeeded = false;
            try
            {
                codec.Encode(tail, output.Span, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                MediaPacket final = Publish(output, frames);
                bufferedSamples = 0;
                drained = succeeded = true;
                return CodecOutput<MediaPacket>.Available(final);
            }
            finally
            {
                faulted |= !succeeded;
            }
        }

        public void CompleteInput()
        {
            EnsureUsable();
            completed = true;
        }

        public void Reset()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ReleasePacket();
            origin = null;
            accepted = encoded = 0;
            bufferedSamples = 0;
            completed = drained = faulted = false;
            codec.Reset();
        }

        public void Dispose()
        {
            disposed = true;
            ReleasePacket();
            GC.SuppressFinalize(this);
        }

        private void Encode(AudioFrame frame, Span<byte> output, int frames, CancellationToken token)
        {
            int input = 0;
            int remainingFrames = frames;
            if (bufferedSamples != 0)
            {
                input = FrameSamples - bufferedSamples;
                CopyPcm(frame, 0, buffered.AsSpan(bufferedSamples));
                codec.Encode(buffered, output, token);
                remainingFrames--;
                output = output[G729Speech.BytesPerFrame..];
            }
            if (frame.Format.SampleFormat == AudioSampleFormat.Signed16)
            {
                int samples = remainingFrames * FrameSamples;
                ReadOnlySpan<short> pcm = MemoryMarshal.Cast<byte, short>(frame.GetPlane(0).Span);
                codec.Encode(pcm.Slice(input, samples), output, token);
                input += samples;
            }
            else
            {
                for (int i = 0; i < remainingFrames; i++)
                {
                    token.ThrowIfCancellationRequested();
                    CopyPcm(frame, input, buffered);
                    codec.Encode(buffered, output, token);
                    input += FrameSamples;
                    output = output[G729Speech.BytesPerFrame..];
                }
            }
            bufferedSamples = frame.SamplesPerChannel - input;
            CopyPcm(frame, input, buffered.AsSpan(0, bufferedSamples));
        }

        private static void CopyPcm(AudioFrame frame, int offset, Span<short> destination)
        {
            ReadOnlySpan<byte> plane = frame.GetPlane(0).Span;
            if (frame.Format.SampleFormat == AudioSampleFormat.Signed16)
            {
                MemoryMarshal.Cast<byte, short>(plane).Slice(offset, destination.Length).CopyTo(destination);
                return;
            }
            ReadOnlySpan<float> values = MemoryMarshal.Cast<byte, float>(plane).Slice(offset, destination.Length);
            for (int i = 0; i < destination.Length; i++)
            {
                float value = values[i];
                if (!float.IsFinite(value))
                {
                    throw new InvalidDataException("G.729 encoding requires finite PCM samples.");
                }
                destination[i] = (short)Math.Clamp(MathF.Round(Math.Clamp(value, -1f, 1f) * 32768f), short.MinValue, short.MaxValue);
            }
        }

        private MediaPacket Publish(WritableMediaBuffer output, int frames)
        {
            MediaTimestamp timestamp = new(checked(origin!.Value + encoded * sampleTicks), stream.TimeBase);
            int samples = frames * FrameSamples;
            MediaDuration duration = new(checked(samples * sampleTicks), stream.TimeBase);
            long end = checked(encoded + samples);
            using MediaBuffer buffer = output.Publish();
            MediaPacket packet = new(stream.StreamIndex, buffer, timestamp, timestamp, duration, isKeyFrame: encoded == 0);
            encoded = end;
            return packet;
        }

        private void ReleasePacket()
        {
            pending?.Dispose();
            pending = null;
        }

        private void EnsureUsable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted)
            {
                throw new InvalidOperationException("The G.729 encoder requires reset after a failed encoding operation.");
            }
        }
    }
}

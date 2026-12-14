// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.G722
{
    internal class G722Encoder(G722Configuration configuration, EncodedStreamInfo stream, MediaBufferAllocator allocator)
        : IMediaEncoder<AudioFrame>
    {
        private readonly long sampleTicks = stream.TimeBase.Denominator / configuration.SampleRate;
        private readonly G722PayloadEncoder encoder = new(configuration);
        private MediaPacket? pending;
        private MediaTimestamp? origin;
        private short? trailing;
        private long accepted;
        private long encoded;
        private bool completed;
        private bool disposed;
        private bool faulted;

        public EncodedStreamInfo Stream => stream;

        internal static bool IsSupported(AudioFormat format, int sampleRate) =>
            format.SampleRate == sampleRate && format.Channels.Count == 1 &&
            format.SampleFormat is AudioSampleFormat.Signed16 or AudioSampleFormat.Float32;

        public CodecInputStatus TrySend(AudioFrame frame, CancellationToken cancellationToken = default)
        {
            EnsureUsable();
            ArgumentNullException.ThrowIfNull(frame);
            if (completed)
            {
                throw new InvalidOperationException("G.722 encoding input is complete.");
            }
            if (pending is not null)
            {
                return CodecInputStatus.OutputRequired;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsSupported(frame.Format, configuration.SampleRate) || frame.Timestamp is not MediaTimestamp timestamp)
            {
                throw new NotSupportedException("G.722 input requires the configured mono PCM rate and a timestamp.");
            }
            MediaTimestamp start = timestamp.Rescale(stream.TimeBase, TimestampRounding.TowardZero);
            if (start != timestamp || (origin is MediaTimestamp first && start.Value != checked(first.Value + accepted * sampleTicks)))
            {
                throw new InvalidDataException("G.722 input timestamps must be sample-exact and contiguous.");
            }
            long totalAccepted = checked(accepted + frame.SamplesPerChannel);
            bool succeeded = false;
            try
            {
                origin ??= start;
                Encode(frame, cancellationToken);
                accepted = totalAccepted;
                succeeded = true;
                return CodecInputStatus.Accepted;
            }
            finally
            {
                if (!succeeded)
                {
                    faulted = true;
                }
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
            if (trailing is not short last)
            {
                return CodecOutput<MediaPacket>.EndOfStream;
            }
            using WritableMediaBuffer output = allocator.Allocate(configuration.GetPayloadSize(1));
            bool succeeded = false;
            try
            {
                encoder.Encode(default, default, last, output.Span, cancellationToken);
                MediaPacket tail = Publish(output, 1);
                trailing = null;
                succeeded = true;
                return CodecOutput<MediaPacket>.Available(tail);
            }
            finally
            {
                if (!succeeded)
                {
                    faulted = true;
                }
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
            trailing = null;
            accepted = encoded = 0;
            completed = faulted = false;
            encoder.Reset();
        }

        public void Dispose()
        {
            disposed = true;
            ReleasePacket();
            GC.SuppressFinalize(this);
        }

        private void Encode(AudioFrame frame, CancellationToken token)
        {
            int count = frame.SamplesPerChannel;
            int combined = checked(count + (trailing.HasValue ? 1 : 0));
            int remainder = combined % configuration.SamplesPerCode;
            int coded = combined - remainder;
            ReadOnlySpan<byte> input = frame.GetPlane(0).Span;
            bool signed16 = frame.Format.SampleFormat == AudioSampleFormat.Signed16;
            ReadOnlySpan<short> pcm16 = signed16 ? MemoryMarshal.Cast<byte, short>(input) : default;
            ReadOnlySpan<float> pcm32 = signed16 ? default : MemoryMarshal.Cast<byte, float>(input);
            short? next = remainder == 0 ? null : G722PayloadEncoder.ReadSample(pcm16, pcm32, count - 1);
            if (coded != 0)
            {
                using WritableMediaBuffer output = allocator.Allocate(configuration.GetPayloadSize(coded));
                encoder.Encode(pcm16[..(signed16 ? count - remainder : 0)], pcm32[..(signed16 ? 0 : count - remainder)],
                    trailing, output.Span, token);
                token.ThrowIfCancellationRequested();
                pending = Publish(output, coded);
            }
            trailing = next;
        }

        private MediaPacket Publish(WritableMediaBuffer output, int samples)
        {
            MediaTimestamp timestamp = new(checked(origin!.Value.Value + encoded * sampleTicks), stream.TimeBase);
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
                throw new InvalidOperationException("The G.722 encoder requires reset after a failed encoding operation.");
            }
        }
    }
}

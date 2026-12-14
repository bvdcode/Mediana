// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.Transforms;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Mp2
{
    internal class Mp2Decoder : IMediaCodec<MediaPacket, AudioFrame>, IPacketPrerollDecoder
    {
        private readonly Mp2FrameHeader configuration;
        private readonly AudioFormat format;
        private readonly Mp2PacketInput input;
        private readonly MediaBufferAllocator allocator;
        private readonly MediaTimestamp? origin;
        private readonly bool fragmented;
        private readonly int[] positions;
        private MediaTimestamp? nextTime;
        private WritableMediaBuffer? history;
        private long prerollRemaining;
        private bool complete;
        private bool disposed;
        private bool faulted;

        public Mp2Decoder(EncodedStreamInfo stream, Mp2FrameHeader configuration, MediaBufferAllocator allocator)
        {
            this.configuration = configuration;
            this.allocator = allocator;
            origin = nextTime = stream.PresentationOrigin;
            fragmented = stream.Format.Boundary == EncodedPacketBoundary.ArbitraryBytes;
            input = new(stream.StreamIndex, fragmented, allocator);
            format = new(configuration.SampleRate, AudioSampleFormat.Float32, AudioStorageLayout.Interleaved,
                configuration.GetChannelOrder());
            positions = new int[configuration.ChannelCount];
        }

        public int RequiredPrerollPackets => 1;

        public CodecInputStatus TrySend(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            EnsureUsable();
            cancellationToken.ThrowIfCancellationRequested();
            if (complete)
            {
                throw new InvalidOperationException("Layer II input is complete.");
            }
            if (input.HasPacket)
            {
                return CodecInputStatus.OutputRequired;
            }
            input.Accept(packet);
            return CodecInputStatus.Accepted;
        }

        public CodecOutput<AudioFrame> Receive(CancellationToken cancellationToken = default)
        {
            EnsureUsable();
            bool succeeded = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                AudioFrame? frame = input.TryRead(out ReadOnlySpan<byte> data, out Mp2FrameHeader header, out MediaTimestamp? time,
                    out MediaDuration? duration)
                    ? Decode(data, header, time, duration, cancellationToken) : null;
                input.ReleaseConsumedPacket();
                if (frame is not null)
                {
                    succeeded = true;
                    return CodecOutput<AudioFrame>.Available(frame);
                }
                if (complete && input.HasIncompleteFrame)
                {
                    throw new InvalidDataException("The Layer II audio stream ends inside a frame.");
                }
                if (complete) { Release(); }
                succeeded = true;
                return complete ? CodecOutput<AudioFrame>.EndOfStream : CodecOutput<AudioFrame>.InputRequired;
            }
            finally
            {
                if (!succeeded)
                {
                    faulted = true;
                    Release();
                }
            }
        }

        private AudioFrame? Decode(ReadOnlySpan<byte> data, Mp2FrameHeader header, MediaTimestamp? anchor,
            MediaDuration? duration, CancellationToken cancellationToken)
        {
            if (!configuration.MatchesStream(header) || header.Emphasis != 0)
            {
                throw new NotSupportedException("Layer II audio cannot change its sampling format or apply de-emphasis.");
            }
            MediaTimestamp? time = GetFrameTime(anchor);
            int count = AudioPacketTiming.GetPresentationSamples(duration, format.SampleRate, Mp2FrameHeader.SamplesPerFrame);
            history ??= allocator.Allocate(configuration.ChannelCount * MpegAudioSynthesis.HistoryLength * sizeof(float));
            using WritableMediaBuffer output = allocator.Allocate(format.GetBufferSize(Mp2FrameHeader.SamplesPerFrame));
            Span<float> pcm = MemoryMarshal.Cast<byte, float>(output.Span);
            Mp2FrameDecoder.Decode(data, header, MemoryMarshal.Cast<byte, float>(history.Span), positions, pcm, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (prerollRemaining != 0)
            {
                prerollRemaining--;
                return null;
            }
            if (count == 0)
            {
                return null;
            }
            using MediaBuffer storage = output.Publish();
            if (count == Mp2FrameHeader.SamplesPerFrame)
            {
                return new(format, count, storage, time);
            }
            using MediaBuffer samples = storage.Slice(0, format.GetBufferSize(count));
            return new(format, count, samples, time);
        }

        private MediaTimestamp? GetFrameTime(MediaTimestamp? anchor)
        {
            if (anchor is MediaTimestamp marked)
            {
                if (!fragmented || nextTime is not MediaTimestamp expected || !MatchesPacketClock(expected, marked))
                {
                    nextTime = marked;
                }
            }
            if (nextTime is not MediaTimestamp current)
            {
                return null;
            }
            TimeBase clock = current.TimeBase;
            if (clock.Numerator != 1 || clock.Denominator % format.SampleRate != 0)
            {
                current = current.AlignToTickRate(format.SampleRate);
                clock = current.TimeBase;
            }
            long step = (long)Mp2FrameHeader.SamplesPerFrame * (clock.Denominator / format.SampleRate);
            nextTime = new(checked(current.Value + step), clock);
            return current;
        }

        private bool MatchesPacketClock(MediaTimestamp expected, MediaTimestamp marked)
        {
            TimeBase clock = marked.TimeBase;
            if (expected.Rescale(clock, TimestampRounding.NearestEven) == marked)
            {
                return true;
            }
            if ((long)clock.Numerator * format.SampleRate > clock.Denominator)
            {
                return false;
            }
            return expected.Rescale(clock, TimestampRounding.Floor) == marked ||
                expected.Rescale(clock, TimestampRounding.Ceiling) == marked;
        }

        public void CompleteInput()
        {
            EnsureUsable();
            complete = true;
        }

        public void Reset()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Release();
            Array.Clear(positions);
            nextTime = origin;
            prerollRemaining = 0;
            complete = faulted = false;
        }

        public void ResetForPreroll(long packetCount, bool startsAtStreamBeginning)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(packetCount);
            if (fragmented || !startsAtStreamBeginning && packetCount < RequiredPrerollPackets)
            {
                throw new NotSupportedException("Layer II seeking requires complete frames and one preceding frame.");
            }
            Reset();
            prerollRemaining = packetCount;
        }

        public void Dispose()
        {
            Release();
            disposed = true;
            GC.SuppressFinalize(this);
        }

        private void Release()
        {
            input.Dispose();
            history?.Dispose();
            history = null;
        }

        private void EnsureUsable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted)
            {
                throw new InvalidOperationException("The Layer II decoder has failed and requires reset or disposal.");
            }
        }
    }
}

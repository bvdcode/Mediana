// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Timing;

namespace Mediana.Codecs
{
    internal struct PcmEncoderInput(AudioFormat format, TimeBase clock)
    {
        private readonly int sampleBytes = format.GetBufferSize(1);
        private AudioFrame? pending;
        private int offset;

        public long SampleTicks { get; } = clock.Denominator / format.SampleRate;
        public long? Origin { get; private set; }
        public long AcceptedSamples { get; private set; }
        public readonly bool HasPending => pending is not null;
        public readonly int RemainingSamples => pending is null ? 0 : pending.SamplesPerChannel - offset;

        public readonly bool MatchesFormat(AudioFormat candidate) =>
            candidate.SampleRate == format.SampleRate && candidate.SampleFormat == format.SampleFormat &&
            candidate.Layout == format.Layout && candidate.Channels.SequenceEqual(format.Channels);

        public void Accept(AudioFrame frame, MediaTimestamp timestamp, string discontinuityMessage)
        {
            MediaTimestamp start = timestamp.Rescale(clock, TimestampRounding.TowardZero);
            if (start != timestamp || (Origin is long first && start.Value != checked(first + AcceptedSamples * SampleTicks)))
            {
                throw new InvalidDataException(discontinuityMessage);
            }

            long total = checked(AcceptedSamples + frame.SamplesPerChannel);
            pending = frame.Retain();
            offset = 0;
            Origin ??= start.Value;
            AcceptedSamples = total;
        }

        public readonly ReadOnlySpan<byte> GetSamples(int count) =>
            pending!.GetPlane(0).Span.Slice(offset * sampleBytes, count * sampleBytes);

        public void Consume(int samples)
        {
            AudioFrame frame = pending!;
            offset += samples;
            if (offset == frame.SamplesPerChannel)
            {
                pending = null;
                offset = 0;
                frame.Dispose();
            }
        }

        public void ResetTiming()
        {
            Origin = null;
            AcceptedSamples = 0;
        }

        public void Release<TWorkspace>(ref TWorkspace? workspace, Exception? failure = null,
            MediaPacket? unpublished = null) where TWorkspace : class, IDisposable
        {
            IDisposable?[] resources = [unpublished, pending, workspace];
            pending = null;
            offset = 0;
            workspace = null;
            MediaResourceCleanup.DisposeAll(resources.OfType<IDisposable>(), failure);
        }
    }
}

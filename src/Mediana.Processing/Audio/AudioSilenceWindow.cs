// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Processing.Audio
{
    internal class AudioSilenceWindow : IDisposable
    {
        private const int SilenceBlockSamples = 4096;
        private readonly Func<CancellationToken, ValueTask<AudioFrame?>> readFrame;
        private readonly AudioFormat format;
        private readonly AudioSampleClock clock;
        private readonly MediaBufferAllocator allocator;
        private readonly long end;
        private readonly MediaTimeRange source;
        private readonly long sourceStart;
        private long position;
        private long? previousEnd;
        private AudioFrame? pending;
        private long pendingStart;
        private long pendingEnd;
        private int pendingOffset;
        private bool sourceEnded;

        public AudioSilenceWindow(Func<CancellationToken, ValueTask<AudioFrame?>> readFrame, AudioFormat format,
            MediaTimeRange window, MediaTimeRange source, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(format);
            this.readFrame = readFrame;
            this.format = format;
            this.source = source;
            this.allocator = allocator;
            clock = new(window.Start, format.SampleRate, format.SampleRate);
            end = new MediaTimestamp(window.Duration.Value, window.Duration.TimeBase)
                .Rescale(new(1, format.SampleRate), TimestampRounding.Ceiling).Value;
            sourceStart = Math.Clamp(clock.NearestInputPosition(source.Start), 0, end);
            HasSourceWindow = end > 0 && source.Start != source.End && source.Start.CompareTo(window.End) < 0
                && window.Start.CompareTo(source.End) < 0;
        }

        public bool HasSourceWindow { get; }

        public async ValueTask<AudioFrame?> ReadAsync(CancellationToken token)
        {
            while (position < end)
            {
                token.ThrowIfCancellationRequested();
                if (pending is null && (sourceEnded || !HasSourceWindow))
                {
                    return FillTo(end);
                }
                if (position < sourceStart)
                {
                    return FillTo(sourceStart);
                }
                if (pending is null)
                {
                    pending = await readFrame(token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if (pending is null)
                    {
                        sourceEnded = true;
                        continue;
                    }
                    SetPendingBounds(pending);
                    if (pendingEnd <= position || pendingEnd <= pendingStart)
                    {
                        pending.Dispose();
                        pending = null;
                        continue;
                    }
                }
                if (pendingStart > position)
                {
                    return FillTo(Math.Min(pendingStart, end));
                }
                using AudioFrame frame = pending;
                pending = null;
                int offset = checked(pendingOffset + (int)(position - pendingStart));
                int count = (int)(Math.Min(pendingEnd, end) - position);
                AudioFrame result = AudioTrimmer.Select(frame, offset, count, clock.AtOutput(position), allocator, token);
                position += count;
                return result;
            }
            return null;
        }

        private void SetPendingBounds(AudioFrame frame)
        {
            PcmSampleAccess.RequireFormat(frame.Format, format);
            MediaTimestamp timestamp = frame.Timestamp
                ?? throw new InvalidDataException("Audio gap filling requires known PCM timestamps.");
            long start = clock.NearestInputPosition(timestamp);
            if (start < previousEnd)
            {
                throw new InvalidDataException("Decoded PCM timestamps overlap during audio gap filling.");
            }
            previousEnd = checked(start + frame.SamplesPerChannel);
            pendingOffset = (int)Math.Min(frame.SamplesPerChannel,
                AudioSampleClock.PositionAtOrAfter(source.Start, timestamp, format.SampleRate));
            long exclusive = AudioSampleClock.PositionAtOrAfter(source.End, timestamp, format.SampleRate);
            pendingStart = checked(start + pendingOffset);
            pendingEnd = checked(start + Math.Min(exclusive, frame.SamplesPerChannel));
            sourceEnded = exclusive <= frame.SamplesPerChannel;
        }

        private AudioFrame FillTo(long boundary)
        {
            int samples = (int)Math.Min(boundary - position, SilenceBlockSamples);
            AudioFrame frame = PcmSampleAccess.Silence(format, samples, clock.AtOutput(position), allocator);
            position += samples;
            return frame;
        }

        public void Dispose()
        {
            pending?.Dispose();
            pending = null;
        }
    }
}

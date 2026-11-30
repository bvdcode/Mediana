// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Processing.Audio
{
    internal class WaveformPcmTimeline(Func<CancellationToken, ValueTask<AudioFrame?>> readFrame,
        MediaBufferAllocator allocator, int outputRate) : IDisposable
    {
        private const int MaximumSilenceFrame = 4096;
        private AudioSampleClock? clock;
        private AudioFormat? format;
        private AudioFrame? pending;
        private long position;
        private long pendingPosition;

        public async ValueTask<AudioFrame?> ReadAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (pending is null)
                {
                    pending = await readFrame(cancellationToken).ConfigureAwait(false);
                    if (pending is null)
                    {
                        return null;
                    }
                    if (format is null)
                    {
                        format = pending.Format;
                        clock = new AudioSampleClock(SelectOrigin(pending.Timestamp, format.SampleRate, outputRate),
                            format.SampleRate, format.SampleRate);
                        pendingPosition = 0;
                    }
                    else
                    {
                        PcmSampleAccess.RequireFormat(pending.Format, format);
                        pendingPosition = clock!.LocateWaveformFrame(pending.Timestamp, position);
                    }
                }
                MediaTimestamp? timestamp = clock!.AtOutput(position);
                if (pendingPosition > position)
                {
                    int silence = (int)Math.Min(pendingPosition - position, Math.Min(pending.SamplesPerChannel, MaximumSilenceFrame));
                    AudioFrame gap = CreateSilence(format!, silence, timestamp);
                    position += silence;
                    return gap;
                }
                long end = checked(pendingPosition + pending.SamplesPerChannel);
                AudioFrame frame = pending;
                pending = null;
                if (end <= position)
                {
                    frame.Dispose();
                    continue;
                }
                int offset = (int)(position - pendingPosition);
                position = end;
                if (offset == 0 && frame.Timestamp == timestamp)
                {
                    return frame;
                }
                using (frame)
                {
                    return AudioTrimmer.Select(frame, offset, frame.SamplesPerChannel - offset, timestamp, allocator, cancellationToken);
                }
            }
        }

        private AudioFrame CreateSilence(AudioFormat audioFormat, int samples, MediaTimestamp? timestamp)
        {
            using WritableMediaBuffer writable = allocator.Allocate(audioFormat.GetBufferSize(samples));
            writable.Span.Fill(audioFormat.SampleFormat == AudioSampleFormat.Unsigned8 ? (byte)128 : (byte)0);
            using MediaBuffer buffer = writable.Publish();
            return new(audioFormat, samples, buffer, timestamp);
        }

        private static MediaTimestamp? SelectOrigin(MediaTimestamp? timestamp, int inputRate, int outputRate)
        {
            if (timestamp is not MediaTimestamp initial)
            {
                return null;
            }
            int denominator = initial.ReduceClock().TimeBase.Denominator;
            long rateClock = (long)(inputRate / AudioSampleClock.GreatestCommonDivisor(inputRate, outputRate)) * outputRate;
            int divisor = AudioSampleClock.GreatestCommonDivisor((int)(rateClock % denominator), denominator);
            return (Int128)rateClock / divisor * denominator <= int.MaxValue
                ? initial : initial.Rescale(new(1, inputRate), TimestampRounding.NearestEven);
        }

        public void Dispose()
        {
            pending?.Dispose();
            pending = null;
        }
    }
}

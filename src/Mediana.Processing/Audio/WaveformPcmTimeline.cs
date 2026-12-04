// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Processing.Audio
{
    internal class WaveformPcmTimeline(Func<CancellationToken, ValueTask<AudioFrame?>> readFrame,
        MediaBufferAllocator allocator) : IDisposable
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
                        clock = new AudioSampleClock(pending.Timestamp, format.SampleRate, format.SampleRate);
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
                    AudioFrame gap = PcmSampleAccess.Silence(format!, silence, timestamp, allocator);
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

        public void Dispose()
        {
            pending?.Dispose();
            pending = null;
        }
    }
}

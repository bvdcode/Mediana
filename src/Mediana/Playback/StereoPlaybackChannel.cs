// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Core.Timing;
using Mediana.Processing.Audio;

namespace Mediana
{
    internal class StereoPlaybackChannel(PlaybackAudioTrack track)
    {
        private long? previousEnd;
        public int Offset { get; private set; }
        public long Position { get; private set; }
        public AudioFrame? Frame => track.Pending;
        public int Remaining => (Frame?.SamplesPerChannel ?? 0) - Offset;

        public void Locate(AudioSampleClock clock, int rate)
        {
            if (Offset != 0 || Frame is not AudioFrame frame)
            {
                return;
            }
            if (frame.Format.Channels.Count != 1 || frame.Format.SampleRate != rate)
            {
                throw new NotSupportedException("Stereo playback requires two mono tracks with the same, constant sample rate.");
            }
            MediaTimestamp timestamp = frame.Timestamp!.Value;
            Position = clock.NearestInputPosition(timestamp);
            if (previousEnd is long end && Position != end)
            {
                MediaTimestamp expected = clock.AtOutput(end)!.Value;
                if (expected.Rescale(timestamp.TimeBase, TimestampRounding.NearestEven) == timestamp)
                {
                    Position = end;
                }
                else if (Position < end)
                {
                    throw new InvalidDataException("The mono track contains overlapping audio samples.");
                }
            }
        }

        public void Consume(int count)
        {
            Position = checked(Position + count);
            Offset += count;
            if (Remaining == 0)
            {
                previousEnd = Position;
                Offset = 0;
                track.Take().Dispose();
            }
        }

        public void Reset()
        {
            previousEnd = null;
            Offset = 0;
            Position = 0;
        }
    }
}

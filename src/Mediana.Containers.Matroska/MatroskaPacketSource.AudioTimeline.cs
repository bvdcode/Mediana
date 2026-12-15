// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers.Matroska
{
    internal partial class MatroskaPacketSource
    {
        private void InitializeAudioTimeline(CancellationToken token)
        {
            if (audioTiming is null)
            {
                return;
            }
            for (int stream = 0; stream < tracks.Length; stream++)
            {
                if (!audioTiming.HasStream(stream))
                {
                    continue;
                }
                MediaTimestamp? next = null;
                MediaTimestamp? independent = null;
                MatroskaCodecConfiguration configuration = configurations[stream];
                bool nativeSamples = MatroskaAudioPacketSamples.HasNativeSampleCounts(configuration.Stream.Format);
                int previousBlock = -1;
                long count = index.GetPacketCount(stream);
                for (long packet = 0; packet < count; packet++)
                {
                    token.ThrowIfCancellationRequested();
                    MatroskaPacketAddress address = index.Locate(stream, packet);
                    MatroskaPacketTiming timing = GetTiming(address, packet);
                    MatroskaAudioFrameTiming audio = audioTiming.Get(stream, packet)!.Value;
                    MediaTimestamp timestamp = timing.PresentationTime!.Value;
                    MediaTimestamp? expected = audio.IsDependent ? independent : next;
                    if (expected is MediaTimestamp candidate && (address.BlockIndex == previousBlock ||
                        clocks[stream].MatchesTimestampPrecision(timestamp, candidate)))
                    {
                        timestamp = candidate;
                    }
                    if (!audio.IsDependent && audio.Samples != 0)
                    {
                        long durationTicks;
                        if (nativeSamples)
                        {
                            timestamp = Align(timestamp, audio.SampleRate);
                            durationTicks = (long)audio.Samples * (timestamp.TimeBase.Denominator / audio.SampleRate);
                        }
                        else
                        {
                            MediaDuration period = configuration.FrameDuration ?? timing.Duration!.Value;
                            MediaTimestamp length = new MediaTimestamp(period.Value, period.TimeBase).ReduceClock();
                            int durationClock = length.TimeBase.Denominator;
                            int rate = audio.SampleRate % durationClock == 0 ? audio.SampleRate : durationClock;
                            timestamp = Align(timestamp, rate);
                            durationTicks = length.Rescale(timestamp.TimeBase, TimestampRounding.TowardZero).Value;
                        }
                        independent = timestamp;
                        next = new(checked(timestamp.Value + durationTicks), timestamp.TimeBase);
                    }
                    audioTiming.SetPresentationTime(stream, packet, timestamp);
                    previousBlock = address.BlockIndex;
                }
            }
        }

        private static MediaTimestamp Align(MediaTimestamp timestamp, int rate) =>
            timestamp.TimeBase.Numerator == 1 && timestamp.TimeBase.Denominator % rate == 0
                ? timestamp : timestamp.AlignToTickRate(rate);
    }
}

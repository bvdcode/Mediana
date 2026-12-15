// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Containers.Matroska
{
    /// <summary>Codec representation and known decoded frame period, independent of native track metadata.</summary>
    internal record MatroskaCodecConfiguration(EncodedStreamInfo Stream, MediaDuration? FrameDuration,
        MatroskaMpegAudioHeader? MpegAudioHeader = null)
    {
        public MediaDuration? GetPeriod(MatroskaTrackTiming timing)
        {
            MediaDuration? period = FrameDuration;
            if (period is null && timing.DefaultDurationNanoseconds is ulong nanoseconds)
            {
                if (nanoseconds > long.MaxValue)
                {
                    throw new NotSupportedException("The Matroska default frame duration exceeds the supported nanosecond range.");
                }
                period = new((long)nanoseconds, MatroskaTrackClock.TimeBase);
            }
            return period;
        }

        public void ValidatePacket(ReadOnlySpan<byte> data)
        {
            if (MpegAudioHeader is not MatroskaMpegAudioHeader original)
            {
                return;
            }
            MatroskaMpegAudioHeader header = MatroskaMpegAudioHeader.Read(Stream.CodecId, data, data.Length);
            if (header.Version != original.Version || header.SampleRate != original.SampleRate ||
                header.ChannelCount != original.ChannelCount)
            {
                throw new NotSupportedException("Changes to the Matroska MPEG audio sampling format are not supported.");
            }
        }
    }
}

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaMuxAudio : MatroskaMuxTrack
    {
        private readonly TimeBase sampleClock;
        private readonly int channels;
        private readonly VorbisSetupInfo? vorbis;
        private int previousBlock;

        internal MatroskaMuxAudio(int number, ReadOnlyMemory<byte> configuration, OpusConfiguration opus)
            : base(number, "A_OPUS", configuration)
        {
            channels = opus.ChannelCount;
            sampleClock = new(1, OpusConfiguration.ClockRate);
            CodecDelay = Nanoseconds(opus.PreSkipSamples);
        }

        internal MatroskaMuxAudio(int number, ReadOnlyMemory<byte> configuration, VorbisConfiguration headers)
            : base(number, "A_VORBIS", configuration)
        {
            channels = headers.Identification.ChannelCount;
            sampleClock = new(1, headers.Identification.SampleRate);
            vorbis = VorbisSetupInfo.Read(headers.Identification, headers.SetupHeader.Span);
        }

        public override long CodecDelay { get; }

        internal override void WriteSettings(EbmlOutput output, bool webm)
        {
            if (vorbis is null)
            {
                output.WriteUnsigned(0x56AA, (ulong)CodecDelay);
                output.WriteUnsigned(0x56BB, (ulong)Nanoseconds(OpusConfiguration.SeekPrerollSamples));
            }
            int audio = output.BeginMaster(0xE1);
            int rate = output.ReserveWord(0xB5);
            output.PatchWord(rate, BitConverter.DoubleToUInt64Bits(sampleClock.Denominator));
            output.WriteUnsigned(0x9F, (ulong)channels);
            output.EndMaster(audio);
        }

        internal override MatroskaMuxFrame Describe(MediaPacket packet, long start, TimeBase clock)
        {
            int block = vorbis?.GetBlockSize(packet.Data.Span) ?? 0;
            bool preroll = vorbis is not null && previousBlock == 0;
            int samples = vorbis is null ? OpusPacketInfo.ReadTiming(packet.Data.Span).SampleCount :
                preroll ? 0 : (previousBlock + block) / 4;
            long padding = 0;
            if (packet.SideDataCount != 0)
            {
                if (packet.SideDataCount != 1 || !packet.TryGetSideData(AudioPacketPadding.Kind, out MediaPacketSideDataView side))
                {
                    throw new NotSupportedException("The audio packet contains unsupported Matroska side data.");
                }
                padding = AudioPacketPadding.Read(side).Samples;
            }
            if (!preroll && packet.Duration is MediaDuration interval)
            {
                long supplied = new MediaTimestamp(interval.Value, interval.TimeBase).Rescale(sampleClock, TimestampRounding.NearestEven).Value;
                if (supplied != samples)
                {
                    if (padding != 0 && supplied != samples - padding)
                    {
                        throw new InvalidDataException("The audio presentation duration disagrees with packet padding.");
                    }
                    padding = samples - supplied;
                }
            }
            if (padding < 0 || padding > samples)
            {
                throw new InvalidDataException("The Matroska audio padding exceeds the decoded packet.");
            }
            long stored = packet.StoredPresentationNanoseconds ?? start;
            if (preroll && stored < 0) { stored = 0; }
            long timestamp = Ticks(checked(stored + CodecDelay), clock);
            if (timestamp < 0 || timestamp < LastTimestamp)
            {
                throw new InvalidDataException("Audio timestamps must increase after codec delay compensation.");
            }
            long end = checked(start + Nanoseconds(samples - padding));
            previousBlock = block;
            return new(Number, timestamp, 0, end, true, DiscardPadding: Nanoseconds(padding));
        }

        private long Nanoseconds(long samples) => new MediaTimestamp(samples, sampleClock)
            .Rescale(MatroskaTrackClock.TimeBase, TimestampRounding.NearestEven).Value;
    }
}

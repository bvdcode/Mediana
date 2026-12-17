// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Matroska
{
    /// <summary>Builds one track's timing from block framing and codec prefixes in physical packet order.</summary>
    internal class MatroskaAudioTimingBuilder
    {
        private readonly MatroskaIndexTable<MatroskaAudioFrameTiming> entries;
        private readonly MatroskaAudioSettings settings;
        private readonly MatroskaAudioPacketSamples? clock;
        private readonly MatroskaAc3Programme? programme;
        private readonly bool usesMpegAudioHeader;
        private AudioStreamMetadata? dtsMetadata;

        public MatroskaAudioTimingBuilder(MatroskaCodecConfiguration configuration, MatroskaTrack track,
            MatroskaIndexTable<MatroskaAudioFrameTiming> entries, CancellationToken token)
        {
            this.entries = entries;
            Configuration = configuration;
            settings = track.Audio!.Value;
            EncodedStreamInfo stream = configuration.Stream;
            usesMpegAudioHeader = MatroskaCodecReader.UsesMpegAudioHeader(stream.Format);
            if (MatroskaAudioPacketSamples.HasNativeSampleCounts(stream.Format))
            {
                clock = new(stream, track, token);
                PrefixBytes = clock.PrefixBytes;
            }
            else if (stream.Format == StreamFormats.Ac3 || stream.Format == StreamFormats.Eac3Syncframe)
            {
                programme = new(stream.CodecId, settings);
                PrefixBytes = stream.Format == StreamFormats.Ac3 ? Ac3FrameHeader.HeaderBytes : Eac3FrameMetadata.MaximumPrefixBytes;
            }
            else if (stream.Format == StreamFormats.Dts)
            {
                PrefixBytes = DtsFrameHeader.MaximumHeaderBytes;
            }
            else if (usesMpegAudioHeader)
            {
                PrefixBytes = MatroskaMpegAudioHeader.HeaderBytes;
            }
        }

        public int PrefixBytes { get; }
        public bool HasFrames => entries.Count != 0;
        public MatroskaCodecConfiguration Configuration { get; private set; }

        public static bool RequiresTiming(MatroskaCodecConfiguration configuration) =>
            configuration.Stream.Kind == MediaKind.Audio && (configuration.FrameDuration is not null ||
                MatroskaCodecReader.UsesMpegAudioHeader(configuration.Stream.Format) || configuration.Stream.Format == StreamFormats.Ac3 ||
                configuration.Stream.Format == StreamFormats.Eac3Syncframe || configuration.Stream.Format == StreamFormats.Dts ||
                MatroskaAudioPacketSamples.HasNativeSampleCounts(configuration.Stream.Format));

        public async ValueTask AddBlockAsync(MatroskaBlockReader blocks, int frameCount, long? padding, CancellationToken token)
        {
            int first = entries.Count;
            int preceding = 0;
            int groupStart = first;
            int groupOffset = 0;
            int rate = 0;
            for (int frameIndex = 0; frameIndex < frameCount; frameIndex++)
            {
                token.ThrowIfCancellationRequested();
                MatroskaFrameRange frame = blocks.GetFrame(frameIndex);
                ReadOnlyMemory<byte> prefix = default;
                if (Configuration.FrameDuration is null && PrefixBytes > 0)
                {
                    prefix = await blocks.ReadFramePrefixAsync(frame, PrefixBytes, token).ConfigureAwait(false);
                }
                MatroskaAudioFrameTiming timing = ReadFrame(prefix.Span, frame.Length);
                if (rate != 0 && rate != timing.SampleRate)
                {
                    throw new NotSupportedException("Changes to the Matroska audio sample rate within a lace are not supported.");
                }
                rate = timing.SampleRate;
                if (!timing.IsDependent || frameIndex == 0)
                {
                    if (programme is not null)
                    {
                        for (int previous = groupStart; previous < entries.Count; previous++)
                        {
                            entries.Set(previous, entries.Get(previous) with { IsFinalFrameSetInBlock = false });
                        }
                    }
                    groupStart = entries.Count;
                    groupOffset = preceding;
                    preceding = checked(preceding + timing.Samples);
                }
                entries.Add(timing with
                {
                    PrecedingSamples = groupOffset,
                    IsFinalFrameSetInBlock = programme is not null || frameIndex == frameCount - 1
                });
            }
            if (padding is long nanoseconds && MatroskaAudioPacketSamples.SupportsPadding(Configuration.Stream.Format, nanoseconds))
            {
                TrimBlock(first, preceding, MatroskaAudioPacketSamples.ToSamples(nanoseconds, rate));
            }
        }

        public MatroskaAudioFrameTiming ReadSingleFrame(ReadOnlySpan<byte> frame) =>
            ReadFrame(frame[..Math.Min(frame.Length, PrefixBytes)], frame.Length) with { IsFinalFrameSetInBlock = true };

        public AudioStreamMetadata? Metadata => clock?.Metadata ?? programme?.Metadata ?? dtsMetadata;

        private MatroskaAudioFrameTiming ReadFrame(ReadOnlySpan<byte> prefix, int frameBytes)
        {
            if (clock is not null)
            {
                return new(clock.Metadata.SampleRate, clock.Read(prefix, frameBytes), 0, frameBytes, 0, false);
            }
            if (programme is not null)
            {
                Ac3FrameHeader header = Ac3FrameHeader.Read(prefix);
                if (header.FrameBytes != frameBytes)
                {
                    throw new InvalidDataException("A Matroska AC-3 frame must contain one complete syncframe of its declared codec.");
                }
                if (programme.Observe(header))
                {
                    programme.AddOpening(Eac3FrameMetadata.Read(prefix));
                }
                return new(header.SampleRate, header.SamplesPerFrame, 0, frameBytes, MatroskaAudioFrameTiming.GetIdentity(header), false);
            }
            if (Configuration.Stream.Format == StreamFormats.Dts)
            {
                return ReadDtsFrame(prefix, frameBytes);
            }
            if (usesMpegAudioHeader && Configuration.MpegAudioHeader is null)
            {
                Configuration = MatroskaCodecReader.ResolveMpegHeader(Configuration.Stream, prefix, frameBytes);
            }
            MediaDuration period = Configuration.FrameDuration!.Value;
            int samples = checked((int)(period.Value * period.TimeBase.Numerator));
            return new(period.TimeBase.Denominator, samples, 0, frameBytes, 0, false);
        }

        private MatroskaAudioFrameTiming ReadDtsFrame(ReadOnlySpan<byte> prefix, int frameBytes)
        {
            if (prefix.Length < DtsFrameHeader.MaximumHeaderBytes)
            {
                throw new InvalidDataException("The Matroska DTS header is truncated.");
            }
            DtsFrameHeader header = DtsFrameHeader.Read(prefix);
            if (header.FrameBytes > frameBytes)
            {
                throw new InvalidDataException("The DTS core frame exceeds its Matroska block.");
            }
            if (!header.HasExtensions && header.FrameBytes == frameBytes &&
                (settings.SamplingFrequency != header.SampleRate || settings.OutputSamplingFrequency != header.SampleRate ||
                 settings.Channels != (ulong)header.ChannelCount))
            {
                throw new InvalidDataException("The DTS core format differs from its Matroska track.");
            }
            if (dtsMetadata is null)
            {
                string[] channels = header.GetChannelOrder();
                dtsMetadata = new(header.SampleRate, channels.Length, channelOrder: channels) { CodecProfile = new("DTS Core") };
            }
            return new(header.SampleRate, header.SamplesPerFrame, 0, frameBytes, MatroskaAudioFrameTiming.GetIdentity(header), false);
        }

        private void TrimBlock(int first, int blockSamples, long padSamples)
        {
            if (padSamples < -blockSamples || padSamples > blockSamples)
            {
                throw new InvalidDataException("Matroska audio discard padding exceeds its block duration.");
            }
            int start = Math.Max(0, -(int)padSamples);
            int end = blockSamples - Math.Max(0, (int)padSamples);
            for (int packet = first; packet < entries.Count; packet++)
            {
                MatroskaAudioFrameTiming timing = entries.Get(packet);
                int firstSample = Math.Clamp(start - timing.PrecedingSamples, 0, timing.Samples);
                int lastSample = Math.Clamp(end - timing.PrecedingSamples, 0, timing.Samples);
                if (lastSample - firstSample != timing.Samples)
                {
                    int discarded = firstSample == 0 ? timing.Samples - lastSample : -firstSample;
                    entries.Set(packet, timing with { DiscardedSamples = discarded });
                }
            }
        }

        public AudioStreamMetadata? Complete()
        {
            if (usesMpegAudioHeader && Configuration.MpegAudioHeader is null)
            {
                throw new NotSupportedException("Matroska MPEG audio configuration requires a first frame.");
            }
            programme?.Complete();
            return Metadata;
        }
    }
}

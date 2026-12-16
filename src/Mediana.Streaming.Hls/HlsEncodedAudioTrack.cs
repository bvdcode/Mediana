// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Aac;
using Mediana.Containers;
using Mediana.Containers.Mp4;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Processing.Audio;

namespace Mediana.Streaming.Hls
{
    internal class HlsEncodedAudioTrack : IHlsAudioTrack
    {
        private readonly HlsAacEncoding settings;
        private readonly MediaTimeRange presentation;
        private readonly AudioGapFillOptions? gapFill;
        private readonly int maximumPacketBytes;

        public HlsEncodedAudioTrack(IIndexedContainerReader reader, HlsAacEncoding settings, MediaTimeRange video,
            MediaBufferAllocator allocator, int outputStreamIndex, uint trackId)
            : this(ValidateInput(reader, settings, allocator), video, allocator, outputStreamIndex, trackId) { }

        private static HlsAacEncoding ValidateInput(IIndexedContainerReader reader, HlsAacEncoding settings,
            MediaBufferAllocator allocator)
        {
            EncodedStreamInfo input = reader.Streams.SingleOrDefault(stream => stream.StreamIndex == settings.SourceStreamIndex)
                ?? throw new ArgumentException("The selected audio stream does not exist.", nameof(settings));
            if (input.Kind != MediaKind.Audio) { throw new ArgumentException("The selected stream is not audio.", nameof(settings)); }
            if (settings.Decoder.GetUnsupportedReason(input) is string reason) { throw new NotSupportedException(reason); }
            using (IMediaCodec<MediaPacket, AudioFrame> decoder = settings.Decoder.Create(input, allocator))
            {
                if (settings.Decoder is not IRandomAccessDecoderFactory &&
                    !(reader is IIndexedPrerollReader && decoder is IPacketPrerollDecoder))
                { throw new NotSupportedException("On-demand audio encoding requires indexed decoder restart or bounded preroll."); }
            }
            return settings;
        }

        public HlsEncodedAudioTrack(HlsAacEncoding settings, MediaTimeRange video,
            MediaBufferAllocator allocator, int outputStreamIndex, uint trackId)
        {
            this.settings = settings;
            int sampleRate = settings.InputFormat.SampleRate;
            presentation = settings.FillGapsWithSilence ? SampleWindow(video, sampleRate) : settings.Presentation;
            if (settings.FillGapsWithSilence)
            {
                gapFill = new(settings.InputFormat) { SourcePresentation = settings.Presentation };
            }
            AacEncodingInterval plan = AacEncodingInterval.Create(presentation, presentation, sampleRate);
            if (!plan.HasPackets) { throw new ArgumentException("The audio presentation must contain samples.", nameof(settings)); }
            AudioFormat format = new AudioEncodingPcm(settings.InputFormat, settings.Channels).OutputFormat;
            TimeBase clock = TimeBase.Common(presentation.Start.ReduceClock().TimeBase, new(1, format.SampleRate));
            using AacEncoder encoder = AacEncoder.Create(format, clock, allocator, settings.Options, outputStreamIndex);
            maximumPacketBytes = encoder.MaximumPacketBytes;
            long first = checked(presentation.Start.Rescale(clock, TimestampRounding.TowardZero).Value -
                encoder.PrimingSamples * (clock.Denominator / format.SampleRate));
            Definition = new(encoder.Stream, trackId, first < 0 ? checked(-first) : 0, presentation.End)
            { Recovery = new(Mp4RecoveryKind.Roll, -1) };
        }

        public Mp4AudioTrackDefinition Definition { get; }

        private AacEncodingInterval GetInterval(HlsVideoWindow window)
        {
            MediaTimestamp start = gapFill is not null && window.Number == 0 ? presentation.Start : window.Start;
            return AacEncodingInterval.Create(start, window.End, presentation, settings.InputFormat.SampleRate);
        }

        public void Estimate(MpegTsSizeEstimator estimator, HlsVideoWindow window)
        {
            AacEncodingInterval plan = GetInterval(window);
            if (plan.HasPackets)
            {
                estimator.AddPacketRun(Definition.Stream.StreamIndex, plan.OutputPacketCount, maximumPacketBytes,
                    plan.Output.Start, plan.Output.End);
            }
        }

        public MediaTrackRequest? CreateRequest(HlsVideoWindow window)
        {
            AacEncodingInterval plan = GetInterval(window);
            if (!plan.HasPackets) { return null; }
            return new AudioEncodingRequest(settings.SourceStreamIndex, Definition.Stream.StreamIndex,
                new AacIntervalEncoderFactory(plan, settings.Options), settings.Channels, plan.Input, plan.Output)
            {
                GapFill = gapFill
            };
        }

        private static MediaTimeRange SampleWindow(MediaTimeRange video, int rate)
        {
            MediaTimestamp start = video.Start.AlignToTickRate(rate);
            MediaDuration duration = video.Duration;
            long samples = new MediaTimestamp(duration.Value, duration.TimeBase)
                .Rescale(new(1, rate), TimestampRounding.Ceiling).Value;
            long end = checked(start.Value + samples * (start.TimeBase.Denominator / rate));
            return new(start, new(end, start.TimeBase));
        }
    }
}

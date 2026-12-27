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
        private readonly int? prerollPackets;

        public HlsEncodedAudioTrack(IIndexedContainerReader reader, HlsAacEncoding settings, MediaTimeRange video,
            MediaBufferAllocator allocator, int outputStreamIndex, uint trackId)
            : this(settings, video, allocator, outputStreamIndex, trackId)
        {
            EncodedStreamInfo input = reader.Streams.SingleOrDefault(stream => stream.StreamIndex == settings.SourceStreamIndex)
                ?? throw new ArgumentException("The selected audio stream does not exist.", nameof(settings));
            if (input.Kind != MediaKind.Audio) { throw new ArgumentException("The selected stream is not audio.", nameof(settings)); }
            if (settings.FillGapsWithSilence && reader.GetPacketCount(input.StreamIndex) == 0) { return; }
            if (settings.Decoder.GetUnsupportedReason(input) is string reason) { throw new NotSupportedException(reason); }
            using IMediaCodec<MediaPacket, AudioFrame> decoder = settings.Decoder.Create(input, allocator);
            if (reader is IIndexedPrerollReader && decoder is IPacketPrerollDecoder preroll)
            {
                prerollPackets = preroll.RequiredPrerollPackets;
            }
            else if (settings.Decoder is not IRandomAccessDecoderFactory)
            {
                throw new NotSupportedException("On-demand audio encoding requires indexed decoder restart or bounded preroll.");
            }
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

        public bool ExtendWindow(IIndexedPacketTimingReader reader, HlsVideoWindow window, HlsCueRange range,
            CancellationToken token)
        {
            AacEncodingInterval interval = GetInterval(window);
            if (!HasSourceAudio(interval))
            {
                return false;
            }
            int stream = settings.SourceStreamIndex;
            long count = reader.GetPacketCount(stream);
            if (count == 0)
            {
                return false;
            }
            if (TryExtendEnd(reader, range, interval, stream, count, token))
            {
                return true;
            }
            return TryExtendOpening(reader, range, interval, stream, count, token);
        }

        private bool HasSourceAudio(AacEncodingInterval interval) => interval.HasPackets &&
            interval.Input.End.CompareTo(settings.Presentation.Start) > 0 &&
            interval.Input.Start.CompareTo(settings.Presentation.End) < 0;

        private bool TryExtendEnd(IIndexedPacketTimingReader reader, HlsCueRange range, AacEncodingInterval interval,
            int stream, long count, CancellationToken token)
        {
            ContainerPacketTiming last = reader.GetPacketTiming(stream, count - 1, token);
            if (last.PresentationTime is not MediaTimestamp pts || last.Duration is not MediaDuration duration)
            {
                return false;
            }
            TimeBase samples = new(1, settings.InputFormat.SampleRate);
            long end = checked(pts.Rescale(samples, TimestampRounding.NearestEven).Value +
                new MediaTimestamp(duration.Value, duration.TimeBase).Rescale(samples, TimestampRounding.NearestEven).Value);
            return end < interval.Input.End.Rescale(samples, TimestampRounding.NearestEven).Value &&
                end < settings.Presentation.End.Rescale(samples, TimestampRounding.NearestEven).Value &&
                range.ExtendEnd();
        }

        private bool TryExtendOpening(IIndexedPacketTimingReader reader, HlsCueRange range, AacEncodingInterval interval,
            int stream, long count, CancellationToken token)
        {
            if (prerollPackets is not int required || reader is not IIndexedPrerollReader indexed)
            {
                return false;
            }
            MediaTimestamp? first = reader.GetPacketTiming(stream, 0, token).PresentationTime;
            if (first.HasValue && (first.Value.CompareTo(settings.Presentation.Start) <= 0 ||
                first.Value.CompareTo(interval.Input.End) >= 0))
            {
                return false;
            }

            // Local packet zero is not a decoder reset point unless this window includes the stream opening.
            ContainerSeekPoint? output = indexed.FindPrerollOutput(stream, interval.Input.Start, count, token);
            bool clipped = output is null || indexed.GetPrerollStart(stream, output.Value.PacketIndex, required, token).PacketIndex == 0;
            return clipped && range.ExtendOpening();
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

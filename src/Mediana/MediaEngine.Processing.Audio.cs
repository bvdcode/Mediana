// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.Processing.Audio;

namespace Mediana
{
    public partial class MediaEngine
    {
        internal async ValueTask<ProcessedMediaTrack> OpenAudioTrackAsync(AudioEncodingRequest request, MediaTrackInput input, CancellationToken token)
        {
            if (request.Selection is MediaTimeRange overrideSelection) { input = input.WithSelection(overrideSelection); }
            EncodedStreamInfo stream = input.Select(request.InputStreamIndex, MediaKind.Audio);
            MediaDecodePipeline<AudioFrame>? pipeline = null;
            MediaTimeRange? selection = input.GetSelection(stream.StreamIndex, token);
            Func<CancellationToken, ValueTask<AudioFrame?>> read = ReadDecodedAsync;
            if (request.GapFill is AudioGapFillOptions gapFill)
            {
                MediaTimeRange window = input.Selection ?? selection
                    ?? throw new ArgumentException("Audio gap filling requires a finite presentation interval.", nameof(request));
                MediaTimeRange available = selection ?? window;
                if (gapFill.SourcePresentation is MediaTimeRange sourcePresentation)
                {
                    available = MediaTrackInput.Intersect(available, sourcePresentation);
                }
                if (input.Reader.GetPacketCount(stream.StreamIndex) == 0 ||
                    input.Reader is IIndexedPacketTimingReader timing &&
                    timing.GetPacketTiming(stream.StreamIndex, 0, token).PresentationTime is MediaTimestamp firstPacket &&
                    firstPacket.CompareTo(available.End) >= 0)
                {
                    available = new(window.Start, window.Start);
                }
                AudioSilenceWindow padded = input.Resources.Own(new AudioSilenceWindow(
                    read, gapFill.InputFormat, window, available, input.Allocator));
                if (padded.HasSourceWindow && input.Selection is not null)
                {
                    await Decoder().SeekAsync(available.Start, token).ConfigureAwait(false);
                }
                read = padded.ReadAsync;
            }
            else
            {
                if (input.Selection is MediaTimeRange requested)
                {
                    await Decoder().SeekAsync(requested.Start, token).ConfigureAwait(false);
                }
                if (selection is MediaTimeRange range)
                {
                    AudioTrimmer trimmer = input.Resources.OwnAsync(AudioTrimmer.CreateTimeWindow(read, range.Start, range.End, input.Allocator));
                    read = trimmer.ReadFrameAsync;
                }
            }
            using AudioFrame first = await read(token).ConfigureAwait(false)
                ?? throw new InvalidDataException("The selected audio interval contains no samples.");
            int? channels = request.Channels;
            if (channels is null && request.DownmixSurroundToStereo && first.Format.Channels.Count > 2)
            {
                channels = 2;
                request.WarningHandler?.Invoke($"Audio track {stream.StreamIndex}: mixing {first.Format.Channels.Count} channels to stereo.");
            }
            IReadOnlyList<string>? order = channels.HasValue && request.AssumeConventionalSurroundOrder
                ? AudioDownmix.GetConventionalSurroundOrder(first.Format) : null;
            if (order is not null)
            {
                request.WarningHandler?.Invoke($"Audio track {stream.StreamIndex}: assuming channel order {string.Join(", ", order)} for downmix.");
            }
            AudioEncodingPcm converter = new(first.Format, channels, order);
            AudioFrame? opening = input.Resources.Own(converter.Apply(first, input.Allocator, token));
            MediaTimestamp timestamp = opening.Timestamp ?? throw new NotSupportedException("Audio encoding requires known sample timestamps.");
            TimeBase clock = TimeBase.Common(timestamp.ReduceClock().TimeBase, new(1, opening.Format.SampleRate));
            IMediaEncoder<AudioFrame> encoder = input.Resources.Own(request.Encoder.Create(opening.Format, clock, input.Allocator, request.OutputStreamIndex));
            long frames = 0;
            long samples = 0;
            IEncodedPacketSource source = new MediaEncodeSource<AudioFrame>(ReadPreparedAsync, encoder);
            if (request.PacketSelection is MediaTimeRange packetSelection) { source = new PresentationPacketWindow(source, packetSelection); }
            return new(source, () => new(stream.StreamIndex, encoder.Stream, frames, samples, 0, 0,
                (encoder as IAudioEncoderTiming)?.PrimingSamples, (encoder as IAudioEncoderTiming)?.PaddingSamples))
            { HasCompleteEncodedAudio = request.PacketSelection is null };

            MediaDecodePipeline<AudioFrame> Decoder() =>
                pipeline ??= input.Resources.Own(CreateProcessingDecoder(stream, audioDecoders, input));

            async ValueTask<AudioFrame?> ReadDecodedAsync(CancellationToken cancellationToken)
            {
                input.Budget.CountFrameRead();
                return await Decoder().ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            async ValueTask<AudioFrame?> ReadPreparedAsync(CancellationToken cancellationToken)
            {
                AudioFrame? result;
                if (opening is not null) { result = opening; opening = null; }
                else
                {
                    using AudioFrame? frame = await read(cancellationToken).ConfigureAwait(false);
                    result = frame is null ? null : converter.Apply(frame, input.Allocator, cancellationToken);
                }
                if (result is not null)
                {
                    frames = checked(frames + 1);
                    samples = checked(samples + result.SamplesPerChannel);
                }
                return result;
            }
        }
    }
}

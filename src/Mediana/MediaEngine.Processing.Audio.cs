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
            if (request.Selection is MediaTimeRange overrideSelection)
            {
                input = input.WithSelection(overrideSelection);
            }
            (EncodedStreamInfo stream, Func<CancellationToken, ValueTask<AudioFrame?>> read, AudioFrame first) =
                await PrepareAudioInputAsync(request, input, token).ConfigureAwait(false);
            using (first)
            {
                return await OpenEncodedAudioTrackAsync(request, input, stream, read, first, token).ConfigureAwait(false);
            }
        }

        private async ValueTask<(EncodedStreamInfo Stream, Func<CancellationToken, ValueTask<AudioFrame?>> Read, AudioFrame First)> PrepareAudioInputAsync(
            AudioEncodingRequest request, MediaTrackInput input, CancellationToken token)
        {
            EncodedStreamInfo stream = input.Select(request.InputStreamIndex, MediaKind.Audio);
            MediaTimeRange? selection = input.GetSelection(stream.StreamIndex, token);
            (Func<CancellationToken, ValueTask<AudioFrame?>> readDecoded,
                Func<MediaTimestamp, CancellationToken, ValueTask> seekDecoded) = CreateAudioDecoder(stream, input);
            Func<CancellationToken, ValueTask<AudioFrame?>> read = request.GapFill is AudioGapFillOptions gapFill
                ? await CreateGapFilledReaderAsync(gapFill, input, stream, selection, readDecoded, seekDecoded, token,
                    nameof(request)).ConfigureAwait(false)
                : await CreateSelectedReaderAsync(input, selection, readDecoded, seekDecoded, token).ConfigureAwait(false);
            AudioFrame first = await read(token).ConfigureAwait(false)
                ?? throw new InvalidDataException("The selected audio interval contains no samples.");
            return (stream, read, first);
        }

        private (Func<CancellationToken, ValueTask<AudioFrame?>> Read,
            Func<MediaTimestamp, CancellationToken, ValueTask> Seek) CreateAudioDecoder(
            EncodedStreamInfo stream, MediaTrackInput input)
        {
            MediaDecodePipeline<AudioFrame>? pipeline = null;
            return (ReadDecodedAsync, SeekAsync);

            async ValueTask<AudioFrame?> ReadDecodedAsync(CancellationToken cancellationToken)
            {
                input.Budget.CountFrameRead();
                return await Decoder().ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            async ValueTask SeekAsync(MediaTimestamp timestamp, CancellationToken cancellationToken)
            {
                await Decoder().SeekAsync(timestamp, cancellationToken).ConfigureAwait(false);
            }

            MediaDecodePipeline<AudioFrame> Decoder() =>
                pipeline ??= input.Resources.Own(CreateProcessingDecoder(stream, audioDecoders, input));
        }

        private static async ValueTask<Func<CancellationToken, ValueTask<AudioFrame?>>> CreateGapFilledReaderAsync(
            AudioGapFillOptions gapFill, MediaTrackInput input, EncodedStreamInfo stream, MediaTimeRange? selection,
            Func<CancellationToken, ValueTask<AudioFrame?>> readDecoded,
            Func<MediaTimestamp, CancellationToken, ValueTask> seekDecoded, CancellationToken token, string parameterName)
        {
            MediaTimeRange window = input.Selection ?? selection
                ?? throw new ArgumentException("Audio gap filling requires a finite presentation interval.", parameterName);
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
                readDecoded, gapFill.InputFormat, window, available, input.Allocator));
            if (padded.HasSourceWindow && input.Selection is not null)
            {
                await seekDecoded(available.Start, token).ConfigureAwait(false);
            }
            return padded.ReadAsync;
        }

        private static async ValueTask<Func<CancellationToken, ValueTask<AudioFrame?>>> CreateSelectedReaderAsync(
            MediaTrackInput input, MediaTimeRange? selection,
            Func<CancellationToken, ValueTask<AudioFrame?>> readDecoded,
            Func<MediaTimestamp, CancellationToken, ValueTask> seekDecoded, CancellationToken token)
        {
            if (input.Selection is MediaTimeRange requested)
            {
                await seekDecoded(requested.Start, token).ConfigureAwait(false);
            }
            if (selection is MediaTimeRange range)
            {
                AudioTrimmer trimmer = input.Resources.OwnAsync(AudioTrimmer.CreateTimeWindow(
                    readDecoded, range.Start, range.End, input.Allocator));
                return trimmer.ReadFrameAsync;
            }
            return readDecoded;
        }

        private async ValueTask<ProcessedMediaTrack> OpenEncodedAudioTrackAsync(AudioEncodingRequest request, MediaTrackInput input,
            EncodedStreamInfo stream, Func<CancellationToken, ValueTask<AudioFrame?>> read, AudioFrame first, CancellationToken token)
        {
            AudioEncodingPcm converter = CreateAudioConverter(request, stream, first.Format);
            AudioFrame opening = input.Resources.Own(converter.Apply(first, input.Allocator, token));
            IMediaEncoder<AudioFrame> encoder = CreateAudioEncoder(request, input, opening);
            AudioTrackEncodingSource encoded = new(read, converter, input.Allocator, encoder, opening);
            IEncodedPacketSource source = encoded;
            if (request.PacketSelection is MediaTimeRange packetSelection) { source = new PresentationPacketWindow(source, packetSelection); }
            return new(source, () => new(stream.StreamIndex, encoder.Stream, encoded.Frames, encoded.Samples, 0, 0,
                (encoder as IAudioEncoderTiming)?.PrimingSamples, (encoder as IAudioEncoderTiming)?.PaddingSamples))
            { HasCompleteEncodedAudio = request.PacketSelection is null };
        }

        private static AudioEncodingPcm CreateAudioConverter(AudioEncodingRequest request, EncodedStreamInfo stream,
            AudioFormat inputFormat)
        {
            int? channels = request.Channels;
            if (channels is null && request.DownmixSurroundToStereo && inputFormat.Channels.Count > 2)
            {
                channels = 2;
                request.WarningHandler?.Invoke($"Audio track {stream.StreamIndex}: mixing {inputFormat.Channels.Count} channels to stereo.");
            }
            IReadOnlyList<string>? order = channels.HasValue && request.AssumeConventionalSurroundOrder
                ? AudioDownmix.GetConventionalSurroundOrder(inputFormat) : null;
            if (order is not null)
            {
                request.WarningHandler?.Invoke($"Audio track {stream.StreamIndex}: assuming channel order {string.Join(", ", order)} for downmix.");
            }
            return new AudioEncodingPcm(inputFormat, channels, order);
        }

        private static IMediaEncoder<AudioFrame> CreateAudioEncoder(AudioEncodingRequest request, MediaTrackInput input,
            AudioFrame opening)
        {
            MediaTimestamp timestamp = opening.Timestamp
                ?? throw new NotSupportedException("Audio encoding requires known sample timestamps.");
            TimeBase clock = TimeBase.Common(timestamp.ReduceClock().TimeBase, new(1, opening.Format.SampleRate));
            return input.Resources.Own(request.Encoder.Create(opening.Format, clock, input.Allocator, request.OutputStreamIndex));
        }
    }
}

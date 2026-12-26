// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.Mp4;
using Mediana.Containers.Wave;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana
{
    public static partial class MediaFile
    {
        /// <summary>Writes the selected tracks into the supplied destination. Discard partial output on failure.</summary>
        public static async Task<MediaConversionResult> ConvertAsync(Stream input, Stream destination,
            MediaConversionOptions options, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(options);
            MediaInput.ValidateDestination(input, destination);
            options.ValidateOutput();
            await using MediaInput file = await MediaInput.OpenAsync(input, cancellationToken).ConfigureAwait(false);
            if (!destination.CanSeek && options.Format is MediaOutputFormat.Wave or MediaOutputFormat.Mp3)
            {
                await using FileStream temporary = MediaInput.CreateTemporaryFile();
                MediaConversionResult result = await WriteAsync(file, temporary, options, cancellationToken).ConfigureAwait(false);
                temporary.Position = 0;
                await temporary.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
                return result;
            }
            return await WriteAsync(file, destination, options, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<MediaConversionResult> WriteAsync(MediaInput file, Stream destination,
            MediaConversionOptions options, CancellationToken token)
        {
            MediaOutputProfile? output = null;
            MediaEngine engine = CreateConversionEngine(options, ref output);
            await using ContainerSession container = await engine.OpenContainerAsync(file.Source, file.Allocator, new(), token)
                .ConfigureAwait(false);
            MediaTracks tracks = MediaTracks.Select(container.Streams, options, options.AudioOnly);
            MediaTimeRange? range = options.Selection(container.Info.DeclaredDuration ?? container.Info.IndexedDuration);
            if (output is null)
            {
                return await WritePcmAsync(engine, container, destination, file, tracks, range, token).ConfigureAwait(false);
            }
            if (!container.CanReadPacketsAt)
            {
                return await WriteSequentialAsync(engine, container, destination, output, tracks, range, token).ConfigureAwait(false);
            }

            return await WriteIndexedAsync(engine, container, destination, file, output, tracks, range, token)
                .ConfigureAwait(false);
        }

        private static MediaEngine CreateConversionEngine(MediaConversionOptions options, ref MediaOutputProfile? output)
        {
            MediaCatalog catalog = new(options.WarningHandler, Mp4TimestampMode.LinearMovie);
            MediaEngineBuilder builder = new();
            catalog.AddContainers(builder);
            catalog.AddAudioDecoders(builder);
            if (options.Format != MediaOutputFormat.Wave)
            {
                output = new(options);
                builder.AddContainerWriter(output.Writer).AddAudioEncoder(output.AudioEncoder);
            }
            if (!options.AudioOnly)
            {
                catalog.AddVideoDecoders(builder);
            }
            return builder.Build();
        }

        private static async Task<MediaConversionResult> WritePcmAsync(MediaEngine engine, ContainerSession container,
            Stream destination, MediaInput file, MediaTracks tracks, MediaTimeRange? range, CancellationToken token)
        {
            int index = tracks.Audio!.StreamIndex;
            if (container.GetPresentationRange(index, token) is MediaTimeRange declared)
            {
                range = range is MediaTimeRange requested ? MediaTrackInput.Intersect(declared, requested) : declared;
            }
            await using AudioSession session = engine.OpenAudio(container, index, token);
            await MediaEngine.ExportPcmCoreAsync(session, destination, new WavePcmWriterFactory(), file.Allocator,
                new() { Selection = range }, null, token).ConfigureAwait(false);
            return new(null, false);
        }

        private static async Task<MediaConversionResult> WriteIndexedAsync(MediaEngine engine, ContainerSession container,
            Stream destination, MediaInput file, MediaOutputProfile output, MediaTracks tracks, MediaTimeRange? range,
            CancellationToken token)
        {

            MediaConversionPlanner planner = new(engine, container, output, range);
            List<MediaTrackRequest> requests = [];
            MediaTrackRequest? videoRequest = null;
            MediaTrackRequest? audioRequest = null;
            if (tracks.Video is not null)
            {
                videoRequest = await planner.VideoAsync(tracks.Video, token).ConfigureAwait(false);
                requests.Add(videoRequest);
            }
            if (tracks.Audio is not null)
            {
                audioRequest = await planner.AudioAsync(tracks.Audio, requests.Count, token).ConfigureAwait(false);
                requests.Add(audioRequest);
            }
            await engine.ProcessIndexedAsync(container, destination, output.Writer.FormatId, requests, file.Allocator,
                new() { Selection = range, ApplyPresentationEdits = output.Writer is Mp4WriterFactory }, token).ConfigureAwait(false);
            return new(videoRequest is null ? null : videoRequest is PacketCopyRequest,
                audioRequest is null ? null : audioRequest is PacketCopyRequest);
        }

        private static async Task<MediaConversionResult> WriteSequentialAsync(MediaEngine engine, ContainerSession container,
            Stream destination, MediaOutputProfile output, MediaTracks tracks, MediaTimeRange? range, CancellationToken token)
        {
            List<Core.EncodedStreamInfo> selected = [];
            if (tracks.Video is not null) { selected.Add(tracks.Video); }
            if (tracks.Audio is not null) { selected.Add(tracks.Audio); }
            MediaConversionOptions options = output.Options;
            if (range is null && !options.EncodeVideo && !options.Resize && !options.EncodeAudio &&
                selected.All(stream => output.CanCopySequential(stream, container.Allocator)))
            {
                await using IContainerWriter writer = output.Writer.Create(destination, selected, container.Allocator);
                await MediaOperations.CopyAsync(container, writer, selected.Select(track => track.StreamIndex).ToArray(),
                    cancellationToken: token).ConfigureAwait(false);
                return new(tracks.Video is null ? null : true, tracks.Audio is null ? null : true);
            }
            if (tracks.Video is not null)
            {
                throw new NotSupportedException("Video conversion requires an indexed input or compatible whole-track copy.");
            }

            AudioTranscodeOptions audio = new()
            {
                StreamIndex = tracks.Audio!.StreamIndex,
                Channels = options.AudioChannels,
                Selection = range
            };
            await using PreparedAudioSource pcm = await PreparedAudioSource.OpenAsync(engine, container, container.Allocator, audio, token)
                .ConfigureAwait(false);
            await engine.TranscodePreparedAsync(pcm, destination, output.AudioEncoder.CodecId, output.Writer.FormatId,
                container.Allocator, audio, null, token).ConfigureAwait(false);
            return new(null, false);
        }
    }
}

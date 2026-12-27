// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.IO;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Encodes the selected video (default: first) and every audio track present into one registered container.
        /// Audio is optional in the source. OmitAudio explicitly selects video only.</summary>
        public async Task<MediaProcessingResult> TranscodeMovieAsync(IByteSource source, Stream destination,
            string videoCodecId, string audioCodecId, string containerFormatId, MediaBufferAllocator allocator,
            MovieTranscodeOptions? options = null, Action<MediaOutputProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            ValidateDestination(destination);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new();
            ValidateMovieTranscodeOptions(options);
            await using ContainerSession container = await OpenTranscodeContainerAsync(source, allocator, options.Input,
                options.OmitAudio, options.StreamIndex, cancellationToken).ConfigureAwait(false);
            if (container.Reader is not IIndexedContainerReader indexed)
            { throw new NotSupportedException("Movie transcoding requires an indexed reader."); }
            EncodedStreamInfo video = SelectMovieVideo(container, options);
            List<MediaTrackRequest> tracks = CreateMovieTracks(container, video, videoCodecId, audioCodecId, options);
            await using MediaProcessingSession processing = await OpenProcessingCoreAsync(indexed, tracks, allocator,
                container.Allocator, new() { Input = options.Input }, cancellationToken).ConfigureAwait(false);
            using CountingWriteStream output = new(destination);
            await using IContainerWriter writer = CreateContainerWriter(containerFormatId, output, processing.Streams, allocator);
            CopyMovieLanguages(writer, container, tracks);
            MediaDuration? total = (indexed as IContainerPresentationReader)?.GetPresentationRange(video.StreamIndex, cancellationToken)?.Duration
                ?? video.CodedDuration;
            MovieTranscodeProgress? progressState = progress is null ? null : new(tracks[0].OutputStreamIndex, output, total, progress);
            MediaProcessingResult result = await processing.WriteAsync(writer,
                progressState is null ? null : progressState.Observe, cancellationToken).ConfigureAwait(false);
            progressState?.Complete();
            return result;
        }

        private static void ValidateMovieTranscodeOptions(MovieTranscodeOptions options)
        {
            if (options.AudioChannels is not (null or 1 or 2))
            {
                throw new ArgumentOutOfRangeException(nameof(options.AudioChannels));
            }
            if (options.ParallelVideoFrameCapacity is <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options.ParallelVideoFrameCapacity));
            }
        }

        private EncodedStreamInfo SelectMovieVideo(ContainerSession container, MovieTranscodeOptions options) =>
            container.Streams.FirstOrDefault(stream => stream.Kind == MediaKind.Video &&
                (options.StreamIndex is null || stream.StreamIndex == options.StreamIndex))
                ?? throw new NotSupportedException("The input contains no matching video stream.");

        private List<MediaTrackRequest> CreateMovieTracks(ContainerSession container, EncodedStreamInfo video,
            string videoCodecId, string audioCodecId, MovieTranscodeOptions options)
        {
            List<MediaTrackRequest> tracks = [new VideoEncodingRequest(video.StreamIndex, 0, FindOutput(videoEncoders, videoCodecId), options)
            {
                BufferPreparedFrames = options.BufferPreparedFrames || options.ParallelVideoFrameCapacity.HasValue,
                IndependentGroupFrameCapacity = options.ParallelVideoFrameCapacity
            }];
            if (!options.OmitAudio)
            {
                foreach (EncodedStreamInfo audio in container.Streams.Where(stream => stream.Kind == MediaKind.Audio))
                {
                    tracks.Add(new AudioEncodingRequest(audio.StreamIndex, tracks.Count, FindOutput(audioEncoders, audioCodecId), options.AudioChannels)
                    {
                        DownmixSurroundToStereo = options.DownmixSurroundToStereo,
                        AssumeConventionalSurroundOrder = options.AssumeConventionalSurroundOrder,
                        WarningHandler = options.WarningHandler
                    });
                }
            }
            return tracks;
        }

        private static void CopyMovieLanguages(IContainerWriter writer, ContainerSession container,
            IReadOnlyList<MediaTrackRequest> tracks)
        {
            if (writer is not IContainerTrackLanguageWriter languages || container.Info.StreamInfo is not { } declarations)
            {
                return;
            }
            foreach (MediaTrackRequest track in tracks)
            {
                if (declarations.TryGetValue(track.InputStreamIndex, out ContainerStreamInfo? declaration) && declaration.Language is string language)
                {
                    languages.SetTrackLanguage(track.OutputStreamIndex, language);
                }
            }
        }
    }
}

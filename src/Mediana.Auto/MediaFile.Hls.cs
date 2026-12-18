// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.Mp4;
using Mediana.Core.Timing;
using Mediana.Streaming.Hls;

namespace Mediana
{
    public static partial class MediaFile
    {
        /// <summary>Opens one VOD rendition. Keep the borrowed input open until the session is disposed.</summary>
        public static async Task<MediaHlsSession> OpenHlsAsync(Stream input, MediaHlsOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new();
            options.Validate();
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.SegmentDuration, TimeSpan.Zero, nameof(options.SegmentDuration));
            if (options.MaximumSegmentDuration <= TimeSpan.Zero || options.MaximumSegmentBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "Segment limits must be positive.");
            }
            MediaCatalog catalog = new(options.WarningHandler, Mp4TimestampMode.LinearMovie);
            MediaEngine engine = catalog.AddVideoDecoders(catalog.AddAudioDecoders(catalog.AddContainers(new()))).Build();
            MediaInput file = await MediaInput.OpenAsync(input, cancellationToken).ConfigureAwait(false);
            MediaHlsSession? session = null;
            try
            {
                if (!options.EncodeVideo && !options.Resize && !options.MaximumSegmentBytes.HasValue &&
                    !options.MaximumSegmentDuration.HasValue)
                {
                    session = await OpenDeferredAsync(input, file, engine, options, cancellationToken).ConfigureAwait(false);
                    if (session is not null)
                    {
                        return session;
                    }
                }
                ContainerSession container = await engine.OpenContainerAsync(file.Source, file.Allocator, new(), cancellationToken)
                    .ConfigureAwait(false);
                try
                {
                    MediaTracks tracks = MediaTracks.Select(container.Streams, options);
                    HlsVodOptions settings = PlanOptions(engine, tracks, options) with
                    {
                        AvcPreparation = new(engine) { Encoder = options.VideoEncoder(), Preparation = options.Preparation() }
                    };
                    HlsVodPlan plan = await HlsVodPlanner.CreateAsync(container, settings, cancellationToken).ConfigureAwait(false);
                    session = new(input, file, container, plan);
                    return session;
                }
                finally
                {
                    if (session is null)
                    {
                        await container.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                if (session is null)
                {
                    await file.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        private static async Task<MediaHlsSession?> OpenDeferredAsync(Stream input, MediaInput file, MediaEngine engine,
            MediaHlsOptions options, CancellationToken token)
        {
            IContainerCueIndex? cues = null;
            MediaHlsSession? session = null;
            try
            {
                cues = await engine.OpenCuesAsync(file.Source, file.Allocator, options.VideoStreamIndex, token).ConfigureAwait(false);
                if (cues is null)
                {
                    return null;
                }
                MediaTracks tracks = MediaTracks.Select(cues.Streams, options);
                HlsVodOptions settings = PlanOptions(engine, tracks, options);
                HlsDeferredVodPlan plan = await HlsVodPlanner.CreateDeferredAsync(cues, file.Allocator, settings, token)
                    .ConfigureAwait(false);
                session = new(input, file, cues, plan);
                return session;
            }
            catch (NotSupportedException error)
            {
                options.WarningHandler?.Invoke($"Using the packet index for HLS: {error.Message}");
                return null;
            }
            finally
            {
                if (cues is not null && session is null)
                {
                    await cues.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        private static HlsVodOptions PlanOptions(MediaEngine engine, MediaTracks tracks, MediaHlsOptions options) => new()
        {
            Planning = new() { TargetDuration = new(options.SegmentDuration.Ticks, TimeBase.TimeSpanTicks) },
            MaximumSegmentDuration = options.MaximumSegmentDuration is TimeSpan limit
                ? new(limit.Ticks, TimeBase.TimeSpanTicks) : null,
            Transport = new() { MaximumOutputBytes = options.MaximumSegmentBytes },
            VideoStreamIndex = tracks.Video!.StreamIndex,
            VideoMode = options.EncodeVideo ? HlsTrackMode.Encode : HlsTrackMode.Automatic,
            AudioStreamIndex = tracks.Audio?.StreamIndex,
            AudioMode = options.EncodeAudio ? HlsTrackMode.Encode : HlsTrackMode.Automatic,
            RequireAac = options.RequireAac,
            AacPreparation = tracks.Audio is null ? null : new(engine)
            {
                Encoder = options.AudioEncoder(),
                Channels = options.AudioChannels,
                PreserveCompatibleAudio = true
            }
        };
    }
}

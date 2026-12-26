// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core.Timing;
using Mediana.IO;
using Mediana.Streaming.Hls;

namespace Mediana
{
    public static partial class MediaFile
    {
        /// <summary>Opens one VOD rendition. Keep the borrowed input open until detaching it or disposing the session.</summary>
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
            MediaEngine engine = MediaCatalog.Streaming(options.WarningHandler);
            MediaInput file = await MediaInput.OpenAsync(input, cancellationToken, options.BufferBudgetBytes).ConfigureAwait(false);
            MediaHlsSession? session = null;
            try
            {
                if (!options.EncodeVideo && !options.Resize)
                {
                    session = await OpenDeferredAsync(file, engine, options, cancellationToken).ConfigureAwait(false);
                    if (session is not null)
                    {
                        return session;
                    }
                }
                session = await OpenIndexedAsync(file, engine, options, cancellationToken).ConfigureAwait(false);
                return session;
            }
            catch (NotSupportedException error) when (MediaReadErrors.Classify(error) == MediaReadErrorKind.Unsupported)
            {
                throw Unsupported("HLS planning", error);
            }
            finally
            {
                if (session is null)
                {
                    await file.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        private static async Task<MediaHlsSession> OpenIndexedAsync(MediaInput file, MediaEngine engine,
            MediaHlsOptions options, CancellationToken cancellationToken)
        {
            ContainerSession container = await engine.OpenContainerAsync(file.Source, file.Allocator, new(), cancellationToken)
                .ConfigureAwait(false);
            MediaHlsSession? session = null;
            try
            {
                MediaTracks tracks = MediaTracks.Select(container.Streams, options);
                HlsVodOptions settings = PlanOptions(engine, tracks, options) with
                {
                    AvcPreparation = new(engine) { Encoder = options.VideoEncoder(), Preparation = options.Preparation() }
                };
                HlsVodPlan plan = await HlsVodPlanner.CreateAsync(container, settings, cancellationToken).ConfigureAwait(false);
                session = new(file, container, plan, tracks);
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

        private const int MaximumOpeningWindows = 4;

        private static async Task<MediaHlsSession?> OpenDeferredAsync(MediaInput file, MediaEngine engine,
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
                if (options.MaximumSegmentBytes.HasValue)
                {
                    HlsSegmentSizeCheck check = await plan.CheckSegmentSizesAsync(
                        maximumPacketWindows: MaximumOpeningWindows, cancellationToken: token).ConfigureAwait(false);
                    switch (check.Status)
                    {
                        case HlsSegmentSizeStatus.Verified:
                        case HlsSegmentSizeStatus.Estimated:
                        case HlsSegmentSizeStatus.InspectionLimitReached:
                            break;
                        case HlsSegmentSizeStatus.Unknown:
                        case HlsSegmentSizeStatus.BoundExceedsLimit:
                        case HlsSegmentSizeStatus.MeasuredExcess:
                            throw new CueIndexUnavailableException($"Segment {check.SegmentNumber}: {check.Reason}");
                        case HlsSegmentSizeStatus.InvalidSegment:
                            throw new InvalidDataException($"Segment {check.SegmentNumber}: {check.Reason}");
                        default:
                            throw new InvalidOperationException("Unknown segment size status.");
                    }
                }
                session = new(file, cues, plan, tracks);
                return session;
            }
            catch (CueIndexUnavailableException error) when (MediaReadErrors.Classify(error) == MediaReadErrorKind.Unsupported)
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
            BrowserCompatible = options.BrowserCompatible,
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

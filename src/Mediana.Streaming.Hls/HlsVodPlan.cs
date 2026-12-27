// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Processing;

namespace Mediana.Streaming.Hls
{
    /// <summary>A reusable VOD plan borrowing an immutable indexed reader. Segment writes must not overlap.
    /// Dispose the reader after the last request. A failed destination must be discarded.</summary>
    public class HlsVodPlan : HlsVodSchedule
    {
        private readonly IIndexedPacketTimingReader reader;
        private readonly ContainerSession? container;
        private readonly MediaBufferAllocator allocator;
        private readonly MediaEngine engine;
        private readonly HlsVodOptions options;
        private readonly HlsEncodedAudioTrack? encodedAudio;
        private readonly EncodedStreamInfo video;
        private readonly EncodedStreamInfo? audio;
        private int busy;

        internal HlsVodPlan(IIndexedPacketTimingReader reader, MediaBufferAllocator allocator, MediaEngine engine,
            HlsVodOptions options, HlsVodSegment[] segments, EncodedStreamInfo video, EncodedStreamInfo? audio,
            HlsEncodedAudioTrack? encodedAudio, string? videoReason, string? audioReason, ContainerSession? container)
            : base(options.Transport.MaximumOutputBytes)
        {
            this.reader = reader;
            this.container = container;
            this.allocator = allocator;
            this.engine = engine;
            this.options = options;
            this.video = video;
            this.audio = audio;
            this.encodedAudio = encodedAudio;
            Segments = Array.AsReadOnly(segments);
            VideoCopyRestriction = videoReason;
            AudioCopyRestriction = audioReason;
            Codecs = "avc1." + Convert.ToHexString(video.Configuration.Span.Slice(1, 3));
            if (audio is not null) { Codecs += "," + new HlsAudioTrack(audio).Codecs; }
            TargetDurationSeconds = HlsVodPlaylist.GetTargetDuration(Segments, static item => item.Duration, null);
        }

        public IReadOnlyList<HlsVodSegment> Segments { get; }
        public string? VideoCopyRestriction { get; }
        public string? AudioCopyRestriction { get; }
        public override bool CopiesVideo => Segments[0].VideoPackets.HasValue;
        public override bool CopiesAudio => audio is not null && encodedAudio is null;
        public HlsAacEncoding? AudioEncoding => encodedAudio is null ? null : options.AudioEncoding;
        public bool IndependentSegments => audio is null;
        public string Codecs { get; }
        public override long TargetDurationSeconds { get; }
        public override int SegmentCount => Segments.Count;
        private protected override MediaDuration DurationAt(int number) => Segments[number].Duration;
        private protected override long? ProjectBytes(int number) => Segments[number].Size.MaximumBytes;
        private protected override MpegTsSizeEstimate? KnownBound(int number) => Segments[number].Size;
        private protected override ValueTask<string> GetCodecsAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Codecs);
        }

        internal bool ExtendAudioWindow(HlsCueRange range, CancellationToken token) =>
            encodedAudio?.ExtendWindow(reader, Segments[0].Video, range, token) == true;

        private bool ContinuousCopy => CopiesVideo && encodedAudio is null;

        public override string CreateMediaPlaylist(Func<int, string> segmentUri, int maximumUriCharacters = int.MaxValue) =>
            HlsVodPlaylist.Create(Segments, static segment => segment.Duration, segmentUri, maximumUriCharacters,
                IndependentSegments, TargetDurationSeconds, resetTransport: !ContinuousCopy);

        /// <summary>Use representative complete-transport rates when available. By default both rates use
        /// measured TS lengths and the remaining segments’ transport projections.</summary>
        public HlsVariant CreateVariant(string playlistUri, long? bandwidth = null, long? averageBandwidth = null,
            int? displayWidth = null, int? displayHeight = null)
        {
            HlsUri.Validate(playlistUri, int.MaxValue);
            if (bandwidth is <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(bandwidth));
            }
            HlsVodBandwidth? rates = bandwidth.HasValue ? null : CalculateBandwidth();
            long peak = bandwidth ?? rates!.Value.Peak;
            averageBandwidth ??= rates?.Average;
            if (averageBandwidth is <= 0 || bandwidth.HasValue && averageBandwidth > peak)
            {
                throw new ArgumentOutOfRangeException(nameof(averageBandwidth));
            }
            return new(playlistUri, Codecs, peak, averageBandwidth ?? 0, displayWidth, displayHeight)
            {
                OmitAverageBandwidth = averageBandwidth is null
            };
        }

        public string CreateMasterPlaylist(string playlistUri, long? bandwidth = null, long? averageBandwidth = null,
            int? displayWidth = null, int? displayHeight = null) =>
            HlsMasterPlaylist.Create([CreateVariant(playlistUri, bandwidth, averageBandwidth, displayWidth, displayHeight)]);

        public override async ValueTask<HlsMediaSegment> WriteSegmentAsync(int number, Stream destination,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentOutOfRangeException.ThrowIfNegative(number);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(number, Segments.Count);
            if (!destination.CanWrite) { throw new ArgumentException("The segment requires a writable stream.", nameof(destination)); }
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("VOD segment requests on a shared reader must not overlap.");
            }
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (container is null)
                {
                    return Record(await WriteCoreAsync(number, destination, cancellationToken).ConfigureAwait(false));
                }
                return Record(await container.UseIndexedReaderAsync(current =>
                {
                    if (!ReferenceEquals(reader, current))
                    {
                        throw new InvalidOperationException("The session no longer owns the planned index.");
                    }
                    return WriteCoreAsync(number, destination, cancellationToken).AsTask();
                }).ConfigureAwait(false));
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private async ValueTask<HlsMediaSegment> WriteCoreAsync(int number, Stream destination,
            CancellationToken cancellationToken)
        {
            HlsVodSegment segment = Segments[number];
            HlsVideoWindow window = segment.Video;
            List<MediaTrackRequest> requests = CreateRequests(segment);
            MediaProcessingOptions processing = CreateProcessingOptions(window);
            IndexedVideoIntervals? intervals = container?.VideoIntervals;
            IndexedVideoContinuation? continuation = intervals?.Begin(engine, requests, allocator, processing);
            bool completed = false;
            try
            {
                HlsMediaSegment result = await WriteTracksAsync(number, segment, requests, processing, continuation, destination,
                    cancellationToken).ConfigureAwait(false);
                completed = true;
                return result;
            }
            finally
            {
                intervals?.Finish(completed);
            }
        }

        private List<MediaTrackRequest> CreateRequests(HlsVodSegment segment)
        {
            List<MediaTrackRequest> requests = [VideoRequest(segment)];
            if (segment.AudioPackets is { } range)
            {
                requests.Add(new PacketCopyRequest(audio!.StreamIndex, 1) { PlannedRange = range });
            }
            else if (encodedAudio?.CreateRequest(segment.Video) is MediaTrackRequest encode)
            {
                requests.Add(encode);
            }
            return requests;
        }

        private MediaProcessingOptions CreateProcessingOptions(HlsVideoWindow window) => new()
        {
            Selection = new(window.Start, window.End),
            Input = options.Input
        };

        private async ValueTask<HlsMediaSegment> WriteTracksAsync(int number, HlsVodSegment segment, List<MediaTrackRequest> requests,
            MediaProcessingOptions processing, IndexedVideoContinuation? continuation, Stream destination, CancellationToken cancellationToken)
        {
            await using MediaProcessingSession session = await engine.OpenProcessingCoreAsync(reader, requests, allocator,
                continuation?.Allocator, processing, cancellationToken, continuation).ConfigureAwait(false);
            if (!session.Streams[0].Configuration.Span.SequenceEqual(video.Configuration.Span))
            {
                throw new InvalidDataException("The output video configuration differs from the planned rendition.");
            }
            IReadOnlyList<EncodedStreamInfo> streams = session.Streams;
            if (encodedAudio is not null && streams.Count == 1) { streams = [streams[0], encodedAudio.Definition.Stream]; }
            await using MpegTsWriter writer = ContinuousCopy
                ? MpegTsWriter.CreateIndexedSegment(destination, streams, allocator, segment.Preceding, options.Transport)
                : MpegTsWriter.CreateDiscontinuousSegment(destination, streams, allocator, options.Transport);
            IContainerWriter sink = ContinuousCopy ? new HlsCopySegmentWriter(writer, segment) : writer;
            await session.WriteAsync(sink, cancellationToken).ConfigureAwait(false);
            return new(number, segment.Video.Start.Rescale(HlsClock.Transport, TimestampRounding.NearestEven),
                segment.Duration, writer.BytesWritten);
        }

        private MediaTrackRequest VideoRequest(HlsVodSegment segment)
        {
            if (segment.VideoPackets is { } range)
            {
                return new PacketCopyRequest(options.VideoStreamIndex, 0) { PlannedRange = range };
            }
            HlsAvcEncoding encoding = options.VideoEncoding!;
            return new VideoEncodingRequest(options.VideoStreamIndex, 0, new H264EncoderFactory(encoding.Encoder),
                encoding.Preparation, segment.Video.Start.TimeBase, VideoIntervalAlignment.CompleteFrames)
            {
                BufferPreparedFrames = Environment.ProcessorCount > 1,
                DiscardUnusedPreroll = true
            };
        }
    }
}

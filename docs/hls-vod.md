# Plan MPEG-TS HLS before writing segments

`HlsVodPlanner` plans one H.264 video rendition and an optional audio track.
It accepts an opened `ContainerSession` or an `IIndexedPacketTimingReader` and
a `MediaBufferAllocator`. The reader must expose packet timing and indexed reads.
A forward-only stream cannot serve independent seeks.

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new MatroskaReaderFactory())
    .AddContainer(new AviReaderFactory())
    .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
    .Build();

await using ContainerSession container = await engine.OpenContainerAsync(
    source, allocator, new(), cancellationToken);
HlsVodPlan plan = await HlsVodPlanner.CreateAsync(container, new HlsVodOptions
{
    VideoStreamIndex = videoIndex,
    AudioStreamIndex = audioIndex,
    Planning = new() { TargetDuration = new(6, new(1, 1)) }
}, cancellationToken);

string master = plan.CreateMasterPlaylist("high/index.m3u8");
string media = plan.CreateMediaPlaylist(n => $"segments/{n}.ts");
HlsVodSegment segment = plan.Segments[requestedNumber];
if (segment.Size.GuaranteesFit(maximumBytes))
{
    await plan.WriteSegmentAsync(requestedNumber, destination, cancellationToken);
}
```

The example selects copy-compatible tracks with indexed sizes. Use zero-based stream
indices from the container. A null audio index and no audio encoding settings select
video only. Plan creation reads the packet index and inspects potential AVC restart
points. Readers supporting range access supply prefixes. An inconclusive inspection
can require a complete candidate access unit. No segment is muxed during planning.

The plan borrows the open reader and its immutable input. Serve requests in any
order, including retries, without processing earlier segments. Indexed requests leave
the sequential cursor in place. Keep the container and input alive until the last
request. Serialize operations on one reader. For concurrent requests, use separate
readers. The caller owns each destination and must discard partial output on failure.

## Choose a rendition

| Track mode | Decision |
|---|---|
| `Automatic` | Prefer compatible copy. Supply encoding settings for each track that may need conversion. |
| `Copy` | Require compatible packets and reject conflicting preparation or format constraints. |
| `Encode` | Use the selected decoder and encoder even when compressed copy is possible. |

Set `VideoMode` and `AudioMode` independently. Inspect `CopiesVideo`, `CopiesAudio`,
`VideoCopyRestriction`, `AudioCopyRestriction` and each segment's packet ranges.
An explicit encoding choice can have a null restriction. Output accepts AVC in
length-prefixed or Annex B units, AAC-LC in raw or ADTS framing, and MPEG-1/2
Layer II or III frames. For example, keep AVC and convert MP3 to AAC when a player
requires it.

```csharp
MediaEngine decoders = new MediaEngineBuilder()
    .AddAudioDecoder(new Mp2DecoderFactory())
    .AddAudioDecoder(new Mp3DecoderFactory())
    .Build();
HlsVodOptions rendition = new()
{
    VideoStreamIndex = videoIndex,
    AudioStreamIndex = audioIndex,
    VideoMode = HlsTrackMode.Copy,
    AacPreparation = new(decoders) { Encoder = new() { BitRate = 128000 } },
    Planning = new() { TargetDuration = new(6, new(1, 1)) }
};
HlsVodPlan plan = await HlsVodPlanner.CreateAsync(container, rendition, cancellationToken);
string master = await plan.CreateMasterPlaylistAsync("mobile/index.m3u8", cancellationToken);
```

`AacPreparation` selects AAC output. In automatic mode a compatible AAC track
passes through. Set `AudioMode = HlsTrackMode.Encode` and register its decoder
to process an existing AAC track. For other audio formats, register the relevant
decoder in the same engine. The plan resolves the factory, decodes the opening
PCM frame and uses the last packet, its padding and any presentation edits to
locate the audible interval on the sample grid. Inspect `plan.AudioEncoding` for
the resolved settings. This property is null when audio is copied or absent.

Encoded AAC fills gaps with silence by default. A delayed track keeps its
offset relative to the video. The same sample clock spans the segments, including
the final partial packet. Set `AacPreparation.FillGapsWithSilence = false` for
a continuous source with its own presentation bounds. Use `AacPreparation.Channels`
to request a channel conversion supported by the audio pipeline. When the caller
already knows the decoder, PCM format and exact bounds, provide `AudioEncoding`
instead of `AacPreparation`. Both paths require indexed restart or bounded preroll.

`HlsAvcEncoding` takes a video decoder factory and the actual opening decoded
format, including color and sample aspect ratio. Set `Preparation.MaximumWidth`
and `MaximumHeight` to constrain a rendition. Set `Encoder` for H.264 rate and
coding options. Video encoding requires restart inspection and a display transform.

## Enforce segment limits

The target duration is a preference. Use separate bounds for a player or storage
service that cannot accept an arbitrarily long GOP.

```csharp
HlsVodOptions constrained = rendition with
{
    MaximumSegmentDuration = new(6, new(1, 1)),
    Transport = rendition.Transport with { MaximumOutputBytes = 32L * 1024 * 1024 },
    VideoMode = HlsTrackMode.Automatic,
    VideoEncoding = avcEncoding
};
HlsVodPlan bounded = await HlsVodPlanner.CreateAsync(container, constrained, cancellationToken);
```

The full planner can shorten copied segments at verified restart points. If a
single GOP cannot meet the duration or guaranteed byte limit, automatic mode
uses the supplied video encoder for the rendition. Inspect `VideoCopyRestriction`
for the reason. Explicit copy rejects the request at planning time. Limits apply
to the whole segment, including the final copied audio tail and transport overhead.

Encoded video cuts follow complete frames. Their byte sizes depend on the
encoder output. The writer stops before exceeding the byte limit. Write to a
temporary destination and publish it only on success. To require a proven fit
before any work on a segment, check `Size.GuaranteesFit` first.

## Check a byte limit across the plan

`HlsVodPlan` and `HlsDeferredVodPlan` share the following operations through
`HlsVodSchedule`. A proposed limit applies to this check only. Configure
`Transport.MaximumOutputBytes` on the plan to enforce it during writing.
When both limits are present, the smaller one applies to the check.

```csharp
HlsSegmentSizeCheck check = await plan.CheckSegmentSizesAsync(
    maximumBytes: 8L * 1024 * 1024,
    maximumPacketWindows: 8,
    cancellationToken: cancellationToken);
if (check.SegmentNumber is int number)
{
    Console.WriteLine($"Segment {number} — {check.Reason}");
}
```

The check stops at the first problem in playlist order. Segment numbers start
at zero. `SegmentBytes` is the measured size or packet bound when available.
The check never encodes or muxes media.

| Status | Meaning |
|---|---|
| `Verified` | Every segment has a measured size or an upper bound within the limit. Only this status sets `GuaranteesFit`. |
| `Estimated` | Some intervals passed cue screening alone. |
| `BoundExceedsLimit` | The upper bound is too high to prove the segment fits. Its actual size may be smaller. |
| `MeasuredExcess` | A successful write exceeded the proposed limit. |
| `Unknown` | No bound is available, for example before encoding video. |
| `InvalidSegment` | The local packet index or the selected tracks failed validation. |
| `InspectionLimitReached` | The next required packet window would exceed the requested inspection budget. |

The full plan already has packet bounds. The deferred plan inspects segment
zero and intervals with missing or oversized cue projections. It reuses previous
bounds and measured sizes. `OpenedWindows` counts new packet windows for this
call. Set `verifyAll: true` to require packet checks even for apparently safe
intervals. This can read every segment. Omit `maximumPacketWindows` for an
unlimited check or set it to zero to disallow new reads.

## Segments and manifests

- Copy uses the same AVC boundary logic as `Mp4AvcSegmentPlan`. A segment begins
  on a verified IDR at or after the target interval. Packet ranges follow decode
  order. Presentation intervals account for reordered pictures and must stay
  within their group. Copied audio follows the next video decode boundary. The
  final segment covers a longer copied audio tail.
- Video encoding selects complete frames, decodes the necessary preroll and starts
  a new encoder at each requested interval. AAC encoding uses a shared sample grid.
  The media playlist signals transport resets with `EXT-X-DISCONTINUITY` when
  either track is encoded. Each such segment also sets the MPEG-TS
  `discontinuity_indicator` on the first packet of each PID so demultiplexers
  can distinguish the counter reset from packet loss.
  Pure copy aligns TS continuity counters and bridges PCR
  from the index.
- `TARGETDURATION` rounds the longest planned interval up to seconds. Only
  video-only renditions advertise independent segments. Audio can have decoder
  history, including the MP3 bit reservoir. An individual transport segment can
  be requested without earlier requests even when that tag is absent.
- `CreateVariant` returns a reference for `HlsMasterPlaylist.Create` with a
  caller-selected URI and optional display dimensions. Use aligned rendition
  boundaries and matching target durations for adaptive playback.

## Calculate transport rates

```csharp
HlsVodBandwidth rates = await plan.EstimateBandwidthAsync(cancellationToken);
HlsVariant variant = await plan.CreateVariantAsync("media.m3u8", width, height, cancellationToken);
string master = HlsMasterPlaylist.Create([variant]);
```

Both schedules supply `BANDWIDTH` and `AVERAGE-BANDWIDTH` automatically.
`Peak` is the highest rate over contiguous windows lasting half to one and a
half times the playlist target duration, following [RFC 8216](https://www.rfc-editor.org/rfc/rfc8216#section-4.3.4.2).
`Average` divides all transport bits by the total presentation duration.
Both values include all multiplexed tracks and MPEG-TS overhead and round up
to whole bits per second.

`CalculateBandwidth()` reads no media. It uses measured lengths, then indexed
bounds and finally cue projections. Where no projection exists it extrapolates
from the measured duration and byte count. If no sample is available,
`EstimateBandwidthAsync` can write the first segment to a counting sink. The
asynchronous master and variant methods use this same policy. A deferred master
may also open the first packet window to determine codecs.

Each successful write replaces the estimate for its segment. Retries count
once. Regenerate the master after the last write to use the final rates.
`MeasuredSegments` shows progress. `IsExact` requires every output length and
a valid peak window. If the entire presentation is shorter than half the target
duration, `HasPeakWindow` is false and `Peak` uses the highest single-segment
rate. Manual bandwidth overrides remain available.
See [estimated and measured rates for 255 segments](performance/results/2026-12-17-hls-vod/README.md).

## Transport size

`MpegTsSizeEstimator` also works independently of HLS. Construct it with the
writer's streams, allocator and options. For indexed segments set
`indexedSegment: true` and supply the preceding timeline when applicable.
Call `AddPacket(streamIndex, payloadBytes, decodeTime)` once per access unit in
any order. `Reset(precedingTimeline)` reuses parsed framing for another segment.

`AddPacketTotals` accepts a total payload budget, an access unit count and a
decode time range for one track. It reserves headers and padding per access
unit. For a guaranteed bound, the count, bytes and clock interval must cover
every packet. Using projected inputs produces a projected result.

`Estimate().MaximumBytes` bounds successful output with the selected framing.
It accounts for individual packet sizes, Annex B start codes and AVC parameter
sets, raw AAC to ADTS expansion, PES headers, TS packing, table repetition, PCR
gaps and indexed counter alignment. It treats every AVC unit as a potential IDR.
For AVC copy with AAC encoding the plan also bounds the AAC packet count on the
shared sample grid and applies the encoder's maximum frame budget. This includes
silence inserted for gaps. Missing sizes or clocks and future video encoder
output produce an unknown bound.
`GuaranteesFit(limit)` returns true only for a known upper bound within the limit.
A false result leaves the actual fit undecided. Packet validity is checked by
the writer.

## Deferred input indexes

For an AVC rendition in Matroska with ordered video Cues and a declared duration,
build the media playlist from cue times without loading a complete packet index.
A SeekHead entry for Cues avoids walking the cluster chain. Audio may be copied
or encoded as AAC using the same options as the full planner.

```csharp
await using ReadAheadByteSource buffered = new(source, allocator,
    windowBytes: 64 * 1024, windowCount: 8);
await using IContainerCueIndex cues = await MatroskaReader.OpenCueIndexAsync(
    buffered, allocator, videoIndex, cancellationToken: cancellationToken);
HlsDeferredVodPlan deferred = await HlsVodPlanner.CreateDeferredAsync(
    cues, allocator, rendition, cancellationToken);
string master = await deferred.CreateMasterPlaylistAsync("index.m3u8", cancellationToken);
string playlist = deferred.CreateMediaPlaylist(n => $"segments/{n}.ts");
await deferred.WriteSegmentAsync(requestedNumber, destination, cancellationToken);
```

`Windows` exposes the schedule. Each request opens its own cluster range with
audio preroll and interleaving context, checks the selected cues, AVC restart
points and copy limits before writing, then releases the local packet index.
The playlist marks transport resets with discontinuities. Cue times can differ
from recovered packet cadence, changing the number of segments at a target
boundary. `EstimateSizeAsync` resolves the selected window without muxing.
Serialize operations and keep the source and cue index open.

Automatic AAC preparation searches inward from each end for the first and
last windows containing audio. A late start or early finish can cost more reads.
A write extends its local index for late interleaved packets or missing decoder
history, keeping the original video interval. A long gap can require multiple
cue windows. The synchronous `CreateDeferred` is available for copy and explicit
encoding settings that need no probe.

### Screen segment sizes from Cues

After opening the cue index, estimate one segment, the largest segment, or
enumerate candidates for a byte limit. These operations do no source I/O.

```csharp
const long limit = 8L * 1024 * 1024;
HlsCueSizeEstimate requested = deferred.EstimateSizeFromCues(requestedNumber);
long? peakBytes = deferred.EstimateMaximumSizeFromCues(cancellationToken);
int[] candidates = deferred.EstimateSizesFromCues(cancellationToken)
    .Where(segment => segment.MayExceed(limit))
    .Select(segment => segment.Number)
    .ToArray();
```

`EstimatedMaximumBytes` projects the MPEG-TS output for each scheduled interval.
The calculation uses the declared video cadence and the span between cue
clusters. When available, [CueRelativePosition](https://www.rfc-editor.org/rfc/rfc9559#section-5.1.5.1.2.3)
locates the first excluded block inside the boundary cluster. Otherwise the
whole boundary cluster is counted. `SourceWindowBytes` describes the wider
source range used for packet inspection, including decoder preroll.

The projection charges the interleaved payload once at the AVC expansion rate
and adds PES, TS packing, tables, clock packets and continuity alignment.
Copied audio adds per-packet framing. AAC encoding adds the encoder's packet
budget on the output sample grid, including priming, padding and gap filling.
Unselected tracks and replaced source audio can inflate the projection.

Missing byte positions, video cadence or copied audio configuration leave the
estimate unknown. `MayExceed` includes unknown results, and the playlist maximum
is null if any segment is unknown. Variable cadence and audio interleaving
across cuts can change the result in either direction. Use `EstimateSizeAsync`
for a packet-based bound on a chosen interval. Set `Transport.MaximumOutputBytes`
to enforce a hard limit when writing, even for intervals outside the candidate list.
See [cue projections and written sizes for 825 segments](performance/results/2026-12-16-hls-cue-sizes/README.md).

### Choosing an index

Use the full planner for video encoding, incomplete cues or validation of every
segment before advertising the playlist. Read-ahead is optional. A single window
starts at the requested offset. Multiple windows cache aligned source ranges,
trading a caller-selected memory budget for fewer repeated reads across tracks.

For a metadata query or a local video seek use `MatroskaReader.OpenSeekIndexAsync`
or `AviReader.OpenSeekIndexAsync`. Both return an `IContainerSeekIndex`.

```csharp
await using IContainerSeekIndex directory = await MatroskaReader.OpenSeekIndexAsync(
    source, allocator, cancellationToken: cancellationToken);
await using IIndexedPacketTimingReader window = await directory.OpenVideoWindowAsync(
    videoIndex, interval, cancellationToken);
ContainerSeekPoint? key = window.FindSeekPoint(videoIndex, interval.Start,
    window.GetPacketCount(videoIndex), cancellationToken);
```

Metadata can omit packet-derived codec configuration. The video window preserves
the source time origin, uses local packet indices and can include surrounding
pictures. Matroska cadence recovery starts within the selected clusters, so
sub-tick rounding and the local decode lead can differ from a full index.
Keep one full index for a continuous presentation. `OpenFullAsync` reuses the
directory for that purpose. Ordinary `OpenAsync` and full VOD planning still
use a complete packet index. Segment writes consume only planned ranges and
required decoder preroll.

[Seek measurements and playback checks](performance/results/2026-12-15-hls-seek/README.md)
· [Indexed fMP4 output](hls-on-demand.md)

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
HlsVodOptions rendition = new()
{
    VideoStreamIndex = videoIndex,
    AudioStreamIndex = audioIndex,
    RequireAac = true,
    AudioEncoding = new HlsAacEncoding(audioIndex, new Mp3DecoderFactory(),
        inputPcmFormat, audibleRange, new() { BitRate = 128000 }),
    Planning = new() { TargetDuration = new(4, new(1, 1)) }
};
HlsVodPlan plan = await HlsVodPlanner.CreateAsync(container, rendition, cancellationToken);
string master = plan.CreateMasterPlaylist("mobile/index.m3u8", bandwidth: representativePeak,
    averageBandwidth: representativeAverage, displayWidth: width, displayHeight: height);
```

`HlsAvcEncoding` takes a video decoder factory and the actual opening decoded
format, including color and sample aspect ratio. Set `Preparation.MaximumWidth`
and `MaximumHeight` to constrain a rendition. Set `Encoder` for H.264 rate and
coding options. Video encoding requires restart inspection and a display transform.
`HlsAacEncoding` takes a decoder, its PCM format and the sample-exact audible
interval. Encoding needs restart or indexed bounded preroll. Channel conversion
and explicit silence filling require encoding.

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

## Segments and manifests

- Copy uses the same AVC boundary logic as `Mp4AvcSegmentPlan`. A segment begins
  on a verified IDR at or after the target interval. Packet ranges follow decode
  order. Presentation intervals account for reordered pictures and must stay
  within their group. Copied audio follows the next video decode boundary. The
  final segment covers a longer copied audio tail.
- Video encoding selects complete frames, decodes the necessary preroll and starts
  a new encoder at each requested interval. AAC encoding uses a shared sample grid.
  The media playlist signals transport resets with `EXT-X-DISCONTINUITY` when
  either track is encoded. Pure copy aligns TS continuity counters and bridges PCR
  from the index.
- `TARGETDURATION` rounds the longest planned interval up to seconds. Only
  video-only renditions advertise independent segments. Audio can have decoder
  history, including the MP3 bit reservoir. An individual transport segment can
  be requested without earlier requests even when that tag is absent.
- `CreateVariant` returns a reference for `HlsMasterPlaylist.Create` with a
  caller-selected URI and optional display dimensions. Use aligned rendition
  boundaries and matching target durations for adaptive playback.
- For indexed copy with known bounds, the default peak uses contiguous
  [RFC 8216](https://www.rfc-editor.org/rfc/rfc8216#section-4.3.4.2) windows of
  half to one-and-a-half target durations. It can overstate actual bandwidth.
  For a presentation shorter than half a target, it uses the largest single
  segment rate. Provide a representative complete TS peak in bits per second for
  encoding or unknown bounds. Include all muxed tracks and overhead. The average
  attribute appears only when supplied.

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
HlsDeferredVodPlan deferred = HlsVodPlanner.CreateDeferred(cues, allocator,
    rendition with { VideoMode = HlsTrackMode.Copy }, cancellationToken);
string playlist = deferred.CreateMediaPlaylist(n => $"segments/{n}.ts");
await deferred.WriteSegmentAsync(requestedNumber, destination, cancellationToken);
```

`Windows` exposes the schedule. Each request opens its own cluster range with
audio preroll and interleaving context, checks the selected cues, AVC restart
points and copy limits before writing, then releases the local packet index.
The playlist marks transport resets with discontinuities. Cue times can differ
from recovered packet cadence, changing the number of segments at a target
boundary. `EstimateSizeAsync` resolves the selected window without muxing.
`CreateMasterPlaylistAsync` uses a supplied peak bandwidth and resolves the first
window. Serialize operations and keep the source and cue index open.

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

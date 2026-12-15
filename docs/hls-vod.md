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

`Estimate().MaximumBytes` bounds successful output with the selected framing.
It accounts for individual packet sizes, Annex B start codes and AVC parameter
sets, raw AAC to ADTS expansion, PES headers, TS packing, table repetition, PCR
gaps and indexed counter alignment. It treats every AVC unit as a potential IDR.
Missing sizes or clocks and future encoder output produce an unknown bound.
`GuaranteesFit(limit)` returns true only for a known upper bound within the limit.
A false result leaves the actual fit undecided. Packet validity is checked by
the writer.

## Deferred input indexes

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

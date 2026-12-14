# Streaming and transport recipes

[Documentation](README.md)

For camera input, see [Motion JPEG over HTTP](live-media.md).

Write MPEG transport streams and create HLS playlists through the library or CLI.

- [Writing an MPEG-TS program](#writing-an-mpeg-ts-program)
- [Remuxing to MPEG-TS](#remuxing-to-mpeg-ts)
- [Planning AVC video windows for HLS](#planning-avc-video-windows-for-hls)
- [Serving MP4 as HLS without transcoding](#serving-mp4-as-hls-without-transcoding)
- [Encoding HLS video variants](#encoding-hls-video-variants)
- [Preparing continuous audio HLS](#preparing-continuous-audio-hls)

## Writing an MPEG-TS program

Reference the Mediana.Containers.MpegTs source project and configure the output
with one to sixteen AVC/AAC/MP3 streams. The module depends on container/core
contracts and does not require a video or audio decoder.

```csharp
await using MpegTsWriter writer = MpegTsWriter.Create(output, reader.Streams, allocator);
while (await reader.ReadPacketAsync(cancellationToken) is MediaPacket packet)
{
    using (packet)
    {
        await writer.WritePacketAsync(packet, cancellationToken);
    }
}
await writer.CompleteAsync(cancellationToken);
```

The namespaces are Mediana.Containers.MpegTs and Mediana.Core. Input packets
contain one complete access unit with explicit PTS and DTS. Decode timestamps
must increase within each track and must not decrease across calls. The writer
rescales to the 90 kHz clock with nearest-even rounding and adds the same
configurable offset to all timestamps; the default is one second. Timestamps
must leave a 100 ms lead for the program clock. Use `MaximumTimestampGap` to
restrict the gap between consecutive packet decode timestamps.

AVC requires a length-prefixed configuration and an initial IDR access unit on
each video track. The writer converts NAL lengths to Annex B delimiters, writes
access-unit delimiters and repeats configured SPS/PPS before IDR pictures.
Changing parameter sets, data partitioning and AVC extensions are unsupported.
B pictures can be copied as compressed data. AAC requires AAC-LC, indexed sample
rates, channel configurations 1 through 7 and 1024-sample frames; each raw access
unit is wrapped in one ADTS frame. HE-AAC, program-config elements and other
audio codecs are unsupported.

The output carries PAT/PMT, separate PES timestamps, continuity counters,
adaptation stuffing and PCRs at intervals no greater than 40 ms. Writes work on
a non-seekable Stream, borrow its lifetime and use the supplied allocator for
transport/PES scratch storage and framed access units. CompleteAsync flushes
without closing the destination. Any failed operation faults the writer and
releases its buffers; unfinished or failed output must be discarded.

For a program with one audio track or exactly one AVC track with optional audio,
`BeginSegmentAsync(nextOutput)` flushes the previous borrowed stream and continues
in a different writable stream. The next packet must belong to the program's
clock track: the sole audio track, or the AVC track with an IDR access unit.
PAT/PMT begin the new file;
all PID counters, PCR state and timestamp offsets continue across the boundary.
No stream is closed. A pending empty segment cannot be completed or skipped.
Callers select boundaries and keep audio packets in global decode order.

`CaptureSegmentState()` records the current configuration, limits, clocks and
counters without I/O. After disposing the preceding writer, use
`MpegTsWriter.ResumeSegment(output, state, allocator)` to write the next segment
from that state. Its first packet follows the same clock-track and AVC IDR rules.
Snapshots are immutable,
retain no I/O resources or media buffers and can be reused for requests in any
order. Given the same packets, resumed segments match continuous output byte for
byte. A snapshot does not select packet ranges or prove decoder independence.
Audio decoding can depend on preceding packets; see
[audio transport segment contracts and verification](audio-transport-segments.md).

The writer uses the caller's timeline. The MP4 reader defaults to original media
timestamps; select LinearMovie for the supported edit-list translation before
stream copy. Audio priming/discard metadata and container display matrices are not
represented in TS. This operation does not yet define HLS segment boundaries,
seek or playlists.

## Remuxing to MPEG-TS

TS stream copy accepts AVC/AAC/MP3 tracks from supported MP4/MOV files and native
MPEG-1/2 Layer III files, including renamed inputs. It preserves encoded access
units, applies LinearMovie timestamps to MP4 and adds the writer's one-second
offset. The root command copies all tracks by default; `--stream` selects one:


```sh
dotnet run --project tools/Mediana.Cli -c Release -- \
  remux input.mp4 output.ts
mediana -i input.mp3 output.ts
mediana -i input.mp4 audio.ts --stream 1
```

The sample requires an initial IDR on each video track and timestamps that leave
the required program-clock lead after the offset. It preserves priming, padding
and samples outside the edit interval, so it does not perform sample-accurate
trimming. Replacing an existing output requires confirmation or explicit
`--overwrite` / `-y`. A failed conversion removes its temporary file and preserves
the previous destination. The same command works with
the published Native AOT sample executable.

Tests remux three real MP4/MOV inputs, including AVC with reordered timestamps,
AAC and a High CABAC video-only stream. They compare every compressed slice and
AAC access unit, shifted PTS/DTS in both timeline modes, program tables, PCR cadence,
counters and buffer release in managed execution and Native AOT. Exact byte vectors
also cover framing, CRC, timestamp markers and packet-boundary stuffing.
The transport syntax follows [ITU-T H.222.0](https://www.itu.int/rec/T-REC-H.222.0-201410-S/en).

## Planning AVC video windows for HLS

Reference the Mediana.Streaming.Hls source project and open the MP4 reader in
LinearMovie mode. `Mp4AvcSegmentPlan.CreateAsync(reader, videoStreamIndex, options)`
uses metadata for the complete video timeline and reads payloads only for the
first sample and container sync candidates. Candidate IDR headers are inspected;
ordinary I pictures or false sync flags do not create boundaries. The first
sample must be an IDR. Each subsequent boundary is the first eligible IDR at or
after TargetDuration from the current segment start, rounded up to a video tick.

Each immutable entry records a zero-based first sample/count, presentation start,
video duration and an exclusive decode window. Decode order remains distinct from
presentation order. The final duration follows the last video presentation end.
Nonpositive sample durations, decreasing DTS, leading pictures or presentation
overlap at a chosen IDR boundary fail explicitly. MaximumSegments bounds the plan;
the reader allocator bounds candidate packet storage. Planning and random boundary
reads preserve sequential reader positions.

```sh
dotnet run --project tools/Mediana.Cli -c Release -- \
  hls plan input.mp4 --video-stream 0 --segment-ms 2250
```

The 7.2-second closed-GOP AVC/AAC fixture produces video windows starting at
0, 3 and 6 seconds with durations 3, 3 and 1.2 seconds. Managed and Native AOT
checks verify exact rational times, sample windows and reverse boundary reads.
Transport tests also split the fixture into three files with one writer, retaining
all 36 AVC and 339 AAC packets. Every file and their concatenation pass packet,
timestamp, table, clock and continuity checks in managed execution and Native AOT.
The video plan does not include audio or transport state. The session below binds
them to one source. Neither API declares INDEPENDENT-SEGMENTS. Segment requirements follow
[RFC 8216](https://www.rfc-editor.org/rfc/rfc8216.html).

## Serving MP4 as HLS without transcoding

`Mediana.Streaming.Hls` provides `Mp4HlsSession` for AVC video with optional AAC-LC
or MPEG-1/2 Layer III audio. Open it on an immutable `IRandomAccessByteSource`
and select the streams by index.

```csharp
await using Mp4HlsSession session = await Mp4HlsSession.OpenAsync(source, allocator,
    videoStreamIndex: 0, audioStreamIndex: 1, cancellationToken: cancellationToken);
string playlist = session.CreateVodPlaylist(number => $"segment-{number}.ts");
await session.WriteSegmentAsync(2, output, cancellationToken);
```

The session owns its MP4 reader and borrows the source. Opening builds the video
and audio ranges from the MP4 sample index. Each segment request validates the
starting IDR and writes the indexed packets directly to the destination.

Requests may arrive in any order and repeat. Each reads only its indexed sample
ranges, preserving continuous PID counters, clocks and PTS/DTS across the sequence.
Video wins equal decode-time ties. Audio packets before the next video's decode
start belong to the preceding segment. With B pictures this can place audio before
the first video presentation timestamp in a file. AAC requires PTS equal to DTS,
positive sample durations and increasing decode timestamps.

CreateVodPlaylist returns LF-delimited text for UTF-8 encoding, version 3, a zero
media sequence, VOD and ENDLIST. EXTINF follows actual video boundaries on the
90 kHz transport clock, including any declared audio tail in the last segment;
TARGETDURATION is the ceiling of the largest interval. Segment URIs are supplied
by the application and must be bounded, well-formed URI lines. No variant metadata
or independent-audio claim is inferred.

One session permits one I/O operation at a time. The caller keeps the source
unchanged and alive, manages concurrent sessions and owns every destination.
WriteSegmentAsync flushes without closing it. On failure or cancellation discard
the partial destination; the same segment can be retried using the immutable index.
Disposal releases reader metadata. Segment metadata and playlist formatting remain
available afterward.

This copies compressed streams. It does not encode, resize, normalize display
orientation, recover damaged pictures or trim MP4 edit windows. AAC priming and
padding are preserved; MP4 discard metadata and a shortened last AAC sample duration
are not represented in ADTS. Audio-independent decoding, additional codecs and
multiple renditions remain outside this path. Existing AVC inspection and MPEG-TS
configuration limits apply.

MP3 frames are copied byte-for-byte with MPEG-1/2 transport stream types
`0x03`/`0x04`. Each packet must contain one complete frame with stable sample rate,
version and channel count; VBR and frame padding are preserved. MPEG-2.5 transport
is unsupported. Audio reservoir dependencies and synthesis history remain intact,
so starting a segment alone can lose leading audio; the playlist does not declare
`EXT-X-INDEPENDENT-SEGMENTS` or add preroll. This path supplies continuous stream
copy and does not promise sample-exact independent audio starts.

[MP3-in-MP4 references](../tests/Mediana.Tests/Data/Mp4/MP3.md) cover independent
packet hashes/timestamps, both MPEG versions, TS program tables and repeatable
HLS segments in managed and Linux Native AOT execution.

Managed and Native AOT checks cover the real 36-picture/339-AAC fixture, exact
sample windows, all compressed packets, playlists, transport continuity and repeated
requests in order 2, 0, 1, 2. Error tests cover short range reads, cancellation,
partial output, flush failures, invalid requests and source ownership.

The sample exports the indexed session into a new directory:

```sh
dotnet run --project tools/Mediana.Cli -c Release -- \
  hls create input.mp4 output-hls --video-stream 0 --audio-stream 1 --segment-ms 6000
```

Omit `--audio-stream` for video-only output. The directory's parent
must exist. All files are prepared in a temporary sibling directory, then moved
into place together; an existing destination is preserved and failures remove the
temporary output. The same command works with the Native AOT sample executable.
An independent decoder reads the resulting playlist with all 36 video and 339 AAC
frame hashes matching the source. Each TS file also decodes its 15/15/6 video frames
independently. Managed and Native AOT exports produce identical playlist and segment
bytes; existing-output and failed-export checks preserve destination ownership.

## Encoding HLS video variants

For indexed Matroska, a video track follows its declared frame duration when
all picture timestamps agree with that cadence within one native track tick.
Explicit block durations and timestamps outside that tolerance retain their
container timing. Audio processing advances by decoded samples and uses a
sample-compatible clock. Segment boundaries can use a separate video clock.

```sh
mediana hls encode input.mp4 output-hls --video-only --segment-ms 6000 --qp 26 --widths 1280 640
mediana hls encode input.mp4 output-av --audio-stream 1 --segment-ms 6000 --qp 26 --widths 1280 640
mediana hls encode input.mp4 output-aac --audio-stream 1 --audio-codec Aac --audio-bit-rate 128000 --widths 1280 640
mediana hls encode input.mp4 output-stereo --audio-stream 1 --audio-codec Aac --audio-channels 2 --widths 1280 640
mediana hls encode input.mp4 output-separate --audio-stream 1 --audio-codec Aac --separate-audio --widths 1280 640
```

The command uses the registered video decoder once and encodes one H.264 variant
per requested width. Width bounds round down to even storage sizes
without enlargement; bounds that produce identical dimensions fail. `--widths`
uses space-separated integers and must be the final option. Audio omission is
explicit through `--video-only`; alternatively, `--audio-stream` copies one selected
AAC-LC or MPEG-1/2 Layer III track to every variant. Adding `--audio-codec Aac`
decodes that track and encodes it as AAC-LC. The `--audio-bit-rate` ceiling
defaults to 128000 raw bits per second for every variant;
alternatively, `--audio-bit-rates 96000,128000,192000` assigns one raw ceiling per
width in the same order. The two bitrate options are mutually exclusive. Equal
settings share an encoder; distinct settings encode the same decoded PCM through
independent AAC states. Rate and channel order are preserved unless an explicit
downmix is selected.

`--separate-audio` writes audio-only playlists and video-only variants. Equal audio
settings share one continuous audio rendition, referenced by each matching video
variant. Distinct AAC bitrates have separate audio groups. Completed media
playlists use the same measured target duration and corresponding bitrate window.

Each variant contains IDR-aligned TS segments and a VOD
media playlist. The master playlist records measured peak/average transport bitrates
and the video/audio codec identifiers. Only video-only output declares independent
segments. Copy mode preserves original audio bytes and linear-movie timing.
AAC encoding applies the exact input MP4 sample edit, preserves its movie origin
and writes each selected AAC sequence with its own priming and final tail.
[Per-variant audio verification](hls-audio-rates.md) covers the shared input,
exact packet budgets, complete decoding and master playlist measurements.
[Complete 720p/360p HLS verification](hls-hd-encoding.md) records the full
original film, CPU/RSS comparison with FFmpeg and every output picture and segment.
Segment timelines must match across variants. Output
is prepared in one temporary directory and published together after completion;
errors or cancellation remove it. The library also exposes `AvcHlsWriter` for
streaming encoded packets without a source-container dependency.

Peak bandwidth normally follows the contiguous-segment window in
[RFC 8216 section 4.1](https://www.rfc-editor.org/rfc/rfc8216.html#section-4.1).
For a presentation shorter than half `TARGETDURATION`, that window is undefined.
The CLI estimates `BANDWIDTH` from the largest complete-segment bitrate and logs
a warning; average bandwidth still uses the whole presentation. Library clients
can select this behavior through `HlsBandwidthOptions.PeakMode` on
`HlsWriteOptions` or `HlsRenditionOptions`. Their default requires an eligible RFC window.

The current mode uses I/P video with IDRs aligned to segment targets. Optional
per-variant video packet rates use adaptive QP; otherwise QP is fixed. Full HRD
conformance and perceptual AAC quality remain open.
See [HLS encoding contracts and checks](hls-encoding.md).

## Preparing continuous audio HLS

The library's `AudioHlsWriter` partitions one AAC-LC or MPEG-1/2 Layer III packet
sequence into TS files and a VOD media playlist. Applications can copy audio or
keep one AAC encoder running across all segments. Boundaries follow a fixed grid
from the first coded PTS; final segment duration includes the complete coded tail.
`HlsWriteOptions` supplies the target duration and output limits. Destination
ownership and transport continuation use the same component as `AvcHlsWriter`.

Independent decoding of complete playlists matches continuous reference PCM byte
for byte, including a 12-second stereo AAC preparation from 5.1 input.
`CreateRendition` supplies codec, channel and measured bitrate metadata for
`HlsMasterPlaylist` audio groups. `PlaylistTargetDurationSeconds` selects a common
advertised target for audio and video and their bandwidth measurements. A real
[prepared presentation](hls-prepared-presentation.md) passes complete
master-playlist decoding with video requests in order 1, 0, 1. Chrome/hls.js
completes playback and buffered seeks; exact VOD presentation boundaries and
smooth rendering remain open.
See [audio HLS contracts and checks](audio-hls.md).
See [audio group contracts and checks](hls-audio-groups.md).

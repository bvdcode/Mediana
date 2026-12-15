# MXF input

Register `MxfReaderFactory` from `Mediana.Containers.Mxf` with
`MediaEngineBuilder.AddContainer`. The reader borrows a seekable source of
known length. The standard CLI registers it for probing and conversion.

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new MxfReaderFactory())
    .AddVideoDecoder(new H264AnnexBDecoderFactory())
    .AddVideoDecoder(new Mpeg2DecoderFactory())
    .AddAudioDecoder(new PcmDecoderFactory())
    .Build();

await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
MediaInfo metadata = await engine.ProbeAsync(source);
await using VideoSession session = await engine.OpenVideoAsync(source);
using VideoFrame? frame = await session.ReadFrameAtOrAfterAsync(new MediaTimestamp(1, new TimeBase(1, 1)));
```

## Mappings

The reader follows the material package's source clip references through
the file package, body stream identifier and track number. A multiple
descriptor is resolved by linked track ID. Local tracks retain material
order. References to other files are never opened.

| Input | Indexed data |
|---|---|
| OP1a | Interleaved picture elements and individual sound tracks |
| OP-Atom | A single clip split at variable index offsets, constant edit-unit sizes or PCM sample boundaries |
| AVC | In-band SPS/PPS, Annex B access units, IDR restart points and slice-based presentation order |
| MPEG-2 | Picture access units, including signed temporal offsets and D-10 intra pictures |
| VC-3, ProRes, DV, JPEG 2000 | Intra picture payloads. Packet access does not imply video decoder availability. |
| Broadcast Wave and AES3 | Interleaved 16-, 24- and 32-bit integer PCM |
| D-10 audio | 16- or 24-bit PCM extracted from the declared channels of eight-channel AES3 words |

Opening reads metadata and index sets and probes AVC picture headers.
For closed OP1a partitions with a usable index, the reader maps the first
edit unit's keys to the index entries. It then uses the partition's stream
offset, slice offsets and element deltas to read the picture and sound
headers directly. For indexed AVC pictures with a known bound, a single
read can cover the KLV header and the start of the slice. The reader
extends the window for longer headers. Each lookup checks the track key
and extent. A complete constant-size body can also supply the edit unit
count when the index duration is zero. Areas without usable index
coverage use sequential KLV header reads. An indexed lookup that points
to another track or outside the edit unit raises `InvalidDataException`.

### Clip-wrapped AVC

The default OP-Atom reader requests a short prefix of each picture.
The index's sequence header flag helps size the first read. Actual slice
headers and parameter sets determine picture order and restart points.

For high-latency sources, enable grouping when registering the reader.

```csharp
MxfReaderFactory reader = new(new MxfReadOptions { CoalesceAvcHeaders = true });
```

Each grouped read covers nearby prefixes and the intervening bytes in
one window of up to 4 KiB. This reduces round trips but can transfer much
of a tightly packed clip. Both modes extend reads within the current
picture as needed for longer headers. OP1a and audio reads are unchanged.
See [request counts, transferred bytes and opening times](performance/results/2026-12-15-mxf/clip-headers.md).

### Timing and packet access

The video clock is the exact inverse edit rate. The audio
clock counts samples, including variable sample counts at fractional video
rates. The material timecode appears as the `mxf` / `timecode` text tag.
The clock for playback starts at zero independently of this label.

`IIndexedPacketTimingReader`, `IIndexedPresentationTimingReader` and
`IIndexedPacketRangeReader` expose timing, sizes and independent ranges.
Range reads return the same bytes as a full packet, including unpacked D-10
audio. Index pages and payload leases count against the caller's allocator.
A sequential read follows physical packet order and keeps its own cursor.

The current scope is complete OP1a and OP-Atom files starting at the header
partition, with one source clip per local track at zero origin. Clip-wrapped
video requires an edit-unit index for multiple pictures. AVC requires frame
pictures. Reordered MPEG-2 requires a complete temporal index. Growing
recordings, edit compositions, encrypted essence and writing remain open.

## Verification

[Generated inputs and reference commands](../tests/Mediana.Tests/Data/Mxf/README.md)
and [regression tests](../tests/Mediana.Tests/MxfTests.cs) cover packet
contents, metadata, full decoding, seeking, sample clocks, partial reads,
cancellation, corrupt indexes and memory limits. See the
[packet reading measurements](performance/results/2026-12-15-mxf/README.md),
[indexed opening measurements](performance/results/2026-12-15-mxf/indexed-body.md)
and [AVC frame selection results](performance/results/2026-12-15-mxf/avc-opening.md).

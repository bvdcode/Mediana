# Video and container recipes

[Documentation](README.md)

Open container sessions, decode or encode video, and export frames. See [streaming and transport](streaming-guide.md) for remuxing and segment output.

- [Inspecting sequential packets](#inspecting-sequential-packets)
- [Reading MP4/MOV](#reading-mp4mov)
- [Reading MPEG-TS, MPEG-PS and ASF](#reading-mpeg-ts-mpeg-ps-and-asf)
- [Reducing MPEG-1 and MPEG-2 video latency](#reducing-mpeg-1-and-mpeg-2-video-latency)
- [Decoding H.264](#decoding-h264)
- [Creating a PNG preview](#creating-a-png-preview)
- [Encoding H.264](#encoding-h264)
- [H.264 benchmarks](#h264-benchmarks)
- [Inspecting streams and metadata](#inspecting-streams-and-metadata)

## Inspecting sequential packets

Use `ContainerSession.VisitPacketsAsync` to inspect encoded bytes and timestamps
without decoding. The callback runs synchronously for each packet, while input
reads can wait for more data. For example, this reads up to the first packet
on a selected stream that has a presentation timestamp.

```csharp
await using ContainerSession session = await engine.OpenContainerAsync(source, cancellationToken: token);
MediaPacket? selected = null;
bool ended = await session.VisitPacketsAsync(packet =>
{
    if (packet.StreamIndex != streamIndex || packet.PresentationTime is null)
    {
        return true;
    }
    selected = packet.Retain();
    return false;
}, token);
using MediaPacket? match = selected;
```

The method returns `true` at EOF. Returning `false` from the callback stops
after the current packet. The next visit or `ReadPacketAsync` resumes at the
following packet. Both share `MaxPacketReads`, including EOF checks.
Dispose the session after a read failure, cancellation or callback exception.
Do not reenter the session during a visit.

`MediaPacketView` in `Mediana.Containers` exposes borrowed spans through
`Data` and `GetSideData(index, out kind)`. A retained `MediaPacket` keeps
its payload and side data alive without copying, even after session disposal.
Its backing storage stays charged to the original memory budget until released.
Keep individual leases short when scanning large streams.

When `session.CanRewind` is true, `await session.RewindAsync(token)` reopens the
original reader from the source origin. Returned packets remain valid.
The session keeps its read budget and can rebuild an index. Prefer indexed
reads for individual packets. A [retained download](playback.md#replay-a-download)
can replay before the final byte arrives. Its session keeps the length known at
opening, including an unknown length, so that progressive framing survives
completion. To get a Matroska index, open a new session on the completed source.

Progressive MPEG-PS can visit payloads directly in the input buffer after
track discovery. Other readers use the same callback with a packet owned
for the duration of the call. See [packet reading measurements](performance/results/2026-12-15-pes-reads/README.md).

On forward-only input, progressive MPEG-PS and Matroska allow container detection
to reuse the first read of up to 32 KiB. A short read only needs to satisfy the
signature size. The reader receives the full prefix, including bytes after the
signature. This requires every registered container reader to opt in through
`IContainerReaderFactory.PreferredSequentialReadSize`. The smallest preference
and `MaxProbeBytes` bound the read. Random access, explicit memory budgets,
custom pools, leading ID3 support and combined image detection keep the
signature-sized request. See [short read and first packet timings](performance/results/2026-12-15-ps-short-reads/README.md).

## Reading MP4/MOV

Install the optional Mediana.Containers.Mp4 package to read supported files directly:

```csharp
MediaBufferAllocator allocator = new(64 * 1024 * 1024);
await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
IReadOnlyList<Mp4TrackInfo> tracks = reader.Tracks;
using MediaPacket? packet = await reader.ReadPacketAsync();
```

The namespaces are Mediana.Containers.Mp4, Mediana.Core, Mediana.Core.Memory and
Mediana.IO. Mp4ReaderFactory connects the same reader to MediaEngineBuilder.
H264DecoderFactory connects the source H.264 module to decoded video sessions.

Movie-level `meta` full boxes expose `Metadata` and `CoverArt`. The reader supports
iTunes `mdir` item lists in movie user data and indexed `mdta` keys in a movie
metadata atom. Values retain their namespace, name, declared data type and raw locale;
repeated/localized values remain separate. `Text` decodes UTF-8/UTF-16BE strictly,
and is null for other types. `ReadMetadataValue(index)` returns the original bytes
for binary fields such as track/disc declarations and unsupported data types.
Freeform iTunes keys retain their explicit namespace and name. Text bytes and value
counts have additional configured limits within the existing movie/box budgets.

```csharp
Mp4CoverArtInfo info = reader.CoverArt[0];
using MediaBuffer cover = reader.ReadCoverArt(0);
await output.WriteAsync(cover.Memory);
```

Cover declarations include iTunes `covr` and indexed `com.apple.quicktime.artwork`.
JPEG/PNG/BMP declarations expose a content type; unsupported declarations retain a
null content type and accessible original bytes. The reader does not decode or
validate the image codec. Cover bytes are separate from timed audio/video tracks.
An extracted lease survives reader disposal and retains the full backing movie
metadata allocation. Reading metadata/cover values does not move packet or source
cursors. The `cover` and `cover mp4` commands take input, an image output path and
`--index`; they preserve the original encoding and bytes. Existing files follow
the shared confirmation and `--overwrite` policy.
The caller chooses an output suffix matching the declared image type.

Movie metadata names are not normalized to application fields. Track/media-level
metadata, locale-list resolution, legacy QuickTime user-data text, headerless QuickTime
metadata atoms and other handlers/indexed-key namespaces remain unsupported. Malformed structures, invalid text
and unsupported metadata handlers fail explicitly. See the
[metadata fixtures](../tests/Mediana.Tests/Data/Metadata/README.md) for exact byte,
Unicode and packet comparisons in managed and Linux Native AOT checks.

The reader requires random access and a known source length. It scans box headers,
loads the bounded movie metadata and reads individual samples on demand. It does
not load the media data box while opening. It supports movie metadata at either
end of the file, sample/chunk mapping, decode time runs, signed/unsigned composition
offsets, sync samples and 32/64-bit chunk offsets. Packets are interleaved by decode
time; each track retains its sample order.

`GetSampleInfo(streamIndex, sampleIndex)` resolves the absolute source offset,
encoded size, PTS/DTS, duration and container sync indication without reading media
bytes or allocating a per-sample index. `ReadPacketAtAsync(streamIndex, sampleIndex)`
reads just that encoded sample and returns an owned packet. Both indices are
zero-based; sample order is decode order. These operations preserve every sequential
cursor, also after end of stream, and use the selected timestamp mode. Lookup scans
the compact chunk/timing runs and the sample sizes inside the containing chunk;
it does not read preceding payloads. The mapping follows the
[QuickTime sample lookup](https://developer.apple.com/documentation/quicktime-file-format/using_sample_atoms).
Successive sample lookups advance a separate metadata cursor so a sequential
metadata scan stays linear even when many samples share one chunk.
Reader operations must be sequential. A packet read by index does not initialize
or reset a decoder, and a sync declaration alone does not verify codec-level
segment independence.

AVC streams expose the original avcC configuration and length-prefixed NAL packets.
MP3 `mp4a` entries with ES object type `0x69`/`0x6B` obtain their configuration
from a bounded four-byte read of the first Layer III frame, without moving packet
cursors. Each sample contains one complete MP3 frame. Container declarations
remain available separately from the parsed frame configuration. Empty MP3 tracks,
Layer I/II and free-format audio are unsupported. The existing MP3 decoder can
decode these streams through the public audio session; edit-list trimming remains
an explicit application operation.
AAC streams expose the AudioSpecificConfig and raw access units. Container-declared
audio channels and sample rate are labelled explicitly: codec configuration may
describe different values, which require codec-level interpretation.

Movie duration, track presentation duration, original media duration and edit lists
remain separate. By default, packets use original media timestamps. Select
`Mp4ReadOptions.TimestampMode = Mp4TimestampMode.LinearMovie` to translate one
unit-rate media edit, optionally preceded by one empty edit, into movie time.
Packet PTS/DTS and durations use an exact rational time base, and tracks are merged
by their translated DTS. `reader.Streams` describes that packet time base;
`reader.Tracks` preserves original declarations and edits. Unsupported edit shapes
or an unrepresentable exact time base fail explicitly in this mode. The translation
follows the [QuickTime edit-list mapping](https://developer.apple.com/documentation/quicktime-file-format/edit_list_atom).

Both modes retain every compressed sample, including negative decoder priming,
audio padding and samples outside the edit interval. LinearMovie translates time;
it does not trim media, implement repeated segments or apply non-unit playback
rates. The reader does not apply rotation/display transforms. A sync-sample
flag alone does not establish HLS segment independence.

`Mp4Reader` implements the optional `IIndexedContainerReader` contract. Packet
counts, timestamp-based sync candidates and packet reads by index preserve the
reader's sequential cursors. Candidate lookup uses the sample tables, including
composition offsets and the selected edit-list mapping, without reading encoded
media. A candidate is a container declaration; the decoder must validate that it
can restart there. Sample lookup follows the
[QuickTime seeking procedure](https://developer.apple.com/documentation/quicktime-file-format/seeking_with_a_quicktime_file).

Mp4Reader.DisplayMatrix and Mp4TrackInfo.DisplayMatrix preserve the movie and track
header matrices. A video stream's EncodedStreamInfo.DisplayMatrix composes the track
transform followed by the movie transform. VideoSession.Stream exposes this selected
stream metadata; decoding leaves the raster unchanged. Matrix interpretation follows
the [QuickTime matrix definition](https://developer.apple.com/documentation/quicktime-file-format/matrices).

Fragmented files, encrypted/external data, compressed QuickTime headers, multiple
sample descriptions and other sample/handler types fail explicitly. The current
sample entries include avc1/avc3, hvc1/hev1, av01, mp4v, ac-3/ec-3 and
mp4a with AAC object type 2, 5 or 29, or MPEG-1/2 Layer III under ES object
type indication 0x6B/0x69. Supported QuickTime audio entry versions preserve
their version-specific declarations.
Empty samples, sample sizes above 2 GiB and time scales above Int32.MaxValue are
unsupported. Metadata, codec configuration, boxes, tracks, samples and edits have
configurable limits through Mp4ReadOptions.

Movie storage, header scratch space and returned packet arrays share the supplied
allocator budget. Immutable stream configuration snapshots and managed object
overhead are outside that byte-array accounting; their size/count has separate
limits. Disposing the reader releases its movie storage; retained packets remain valid.

## Reading MPEG-TS, MPEG-PS and ASF

Register `MpegTsReaderFactory` and `MpegPsReaderFactory` from
`Mediana.Containers.MpegTs`, and `AsfReaderFactory` from
`Mediana.Containers.Asf` with `MediaEngineBuilder.AddContainer`.
Complete MPEG reading, progressive MPEG-TS and ASF require known-length
random-access input. Progressive MPEG-PS also accepts forward-only sources
with an unknown length.

For a metadata probe or an early preview, select progressive opening when
registering the MPEG readers.

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new MpegTsReaderFactory(MpegSystemsReadMode.Progressive))
    .AddContainer(new MpegPsReaderFactory(MpegSystemsReadMode.Progressive))
    .AddVideoDecoder(new H264AnnexBDecoderFactory())
    .AddVideoDecoder(new Mpeg2DecoderFactory())
    .Build();
```

Progressive opening discovers tracks from the opening data and reads PES
payloads on demand. A video selection can start before the first audio packet.
For a TS probe, `StreamDiscoveryBytes` controls how far to look for additional
announced tracks after finding media. In MPEG-PS the reader checks the
audio and video bounds in the system header and assembles split codec headers.
`MpegPsReaderFactory.StreamDiscoveryBytes` defaults to 64 KiB. This is a
discovery threshold after finding media. The reader finishes the current PES
even when it crosses the threshold. A selected stream can start sooner.
[Clocked playback](playback.md#play-while-data-arrives) shares one forward
cursor between sound and pictures. Later additions, whole-file duration, packet totals and indexed
seeking require complete opening. A damaged tail may surface during subsequent
reads. The default constructors select `MpegSystemsReadMode.Complete`.

Complete MPEG-PS opening indexes MPEG-1 and MPEG-2 pictures and MPEG Layer II
frames, including frames split across PES packets. The reader builds the index
during a forward scan even when a video PES packet omits its length. Subsequent
seeks reuse the index. See [clocked playback](playback.md) for synchronized presentation.

MPEG-TS and other MPEG-PS payloads expose elementary bytes in PES order with
available PTS and DTS. PES boundaries can split encoded pictures or audio frames.
The ASF reader rejoins split audio/video media objects and reports timestamps
relative to the declared preroll. Check the packet framing when choosing a decoder.

## Reducing MPEG-1 and MPEG-2 video latency

When an encoder guarantees that the video contains only I and P pictures,
enable immediate delivery on the decoder. For example, to read a live MPEG-PS
stream from an `IByteSource` with a known encoder configuration, use
`Mediana.Codecs.Mpeg2` and `Mediana.Containers.MpegTs`.

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new MpegPsReaderFactory(MpegSystemsReadMode.Progressive))
    .AddVideoDecoder(new Mpeg1DecoderFactory { AssumeNoBFrames = true })
    .AddVideoDecoder(new Mpeg2DecoderFactory { AssumeNoBFrames = true })
    .Build();

await using VideoSession video = await engine.OpenVideoAsync(source, cancellationToken: token);
using VideoFrame? first = await video.ReadFrameAsync(token);
```

MPEG-2 sequences with `low_delay = 1` enable immediate delivery automatically.
For arbitrary input, leave `AssumeNoBFrames` at its default of `false`.
The decoder can then hold a reference picture while earlier B pictures arrive.
A B picture in immediate mode raises `InvalidDataException` because later
pictures may already have been presented.

The option removes the wait for another decoded reference picture. Byte
fragments still need enough data to locate the next picture boundary or
reach EOF. A field pair needs both fields. Container discovery, packet
buffering and application-clocked playback can add their own lookahead.
See [first-picture and full-stream measurements](performance/results/2026-12-15-mpeg-low-delay/README.md).

## Decoding H.264

Reference `Mediana.Codecs.H264` and `Mediana.Containers.Mp4`. Register both modules explicitly:

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new Mp4ReaderFactory())
    .AddVideoDecoder(new H264DecoderFactory())
    .Build();
await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
await using VideoSession session = await engine.OpenVideoAsync(source, streamIndex: 0);
MediaTimestamp target = new(1, new TimeBase(1, 1));
await session.SeekAsync(target);
using VideoFrame? frame = await session.ReadFrameAtOrAfterAsync(target);
```

The namespaces are Mediana, Mediana.Codecs.H264, Mediana.Containers.Mp4,
Mediana.Core.Timing, Mediana.Core.Video and Mediana.IO. The example selects the first
frame at or after one second in the original media timeline. It restarts at a
validated IDR access point and decodes forward from there, including reordered
pictures. Null means the stream has ended.

`H264DecoderFactory` opens length-prefixed AVC access units with an `avcC`
configuration. Register `H264AnnexBDecoderFactory` for Annex B access units or
byte-range packets. Indexed Annex B access units can use the same seeking API.
`H264RandomAccessInspector` identifies IDR access points from the bitstream and
checks the slice headers and their parameter sets.
CAVLC supports all seven slice-group map types and arbitrary slice order
when permitted by the profile. See [the ITU slice-group verification](performance/results/2026-12-10-avc-fmo/README.md).
Extended-profile decoding also supports primary SP, secondary SP and SI slices.
See [switching slice verification](performance/results/2026-12-10-avc-switching/README.md).
An auxiliary picture declared by an AVC sequence extension can supply a
full-resolution straight alpha plane in Annex B and MP4 decoding.
See [auxiliary alpha verification](performance/results/2026-12-10-avc-alpha/README.md).
Compatible validation accepts zero padding after the SPS or PPS trailing bits
and reports it through the decoder warning handler. Strict validation rejects
the padding.

The decoder handles CAVLC and CABAC I/P/B pictures with SPS/PPS scaling lists,
8-bit and 10-bit planar 4:2:0, 4:2:2 and 4:4:4, and interlaced frame/field
reconstruction. Monochrome pictures expose one native luma plane at the
coded precision. See [10-bit decoding](h264-high10.md), [4:2:2](h264-chroma-422.md),
[4:4:4 and RGB planes](h264-chroma-444.md), and [PAFF and MBAFF](h264-interlaced.md).
Output frames retain the decoded picture allocation and expose visible plane
geometry, sample aspect ratio, color, presentation timestamp and duration.

See [decoded H.264 storage](h264-frame-memory.md) for ownership and resource checks.
Identical direct-prediction motion is processed in larger regions; see
[H.264 direct prediction](h264-direct-prediction.md) for exact-output checks
and complete HD measurements.

MP4/MOV `colr` descriptions are retained separately from codec labels.
`VideoFormat.GetColorInterpretation()` resolves source precedence; default sRGB
conversion, previews and H.264 encoding use it. `nclx` declares range, while
QuickTime `nclc` preserves the codec range. Probe displays container CICP codes or
ICC profile declarations alongside original codec metadata. ICC transforms and
HDR tone mapping are processing operations with explicit source interpretation. See
[source color contracts](architecture.md#source-color-descriptions).
AVC stream copy to MPEG-TS/HLS writes source CICP colors into configuration and
known in-band SPS parameters, preserving compressed pictures and other header
syntax. ICC-only or unrepresentable descriptions fail before transport output.

Executable checks cover picture order types 0, 1 and 2, delayed output, IDR/MMCO
resets, input completion, cancellation and frame ownership. Deblocking follows
complete picture reconstruction and uses each slice's filter settings.

[Complete HD verification and CPU/memory measurements](real-hd.md) cover a
full original 720p movie, every decoded picture, MPEG-TS copying and VOD HLS.

## Camera buffers and display output

A `VideoFrame` describes visible rows using each plane's byte offset,
stride, active bytes per row and height. The planes may have independent
padding. `VideoFormat.CreateTightLayout()` gives the layout for adjacent
planes without padding. A pair of chroma samples covers two columns and two
rows of progressive video. Round both chroma dimensions up independently.
For example, a 641×359 NV12 frame has 641 luma bytes per row and 642 bytes
per chroma row across 180 chroma rows.

| Input or output | Components | Planar counterpart |
| --- | --- | --- |
| `Nv12` | Y, interleaved Cb/Cr | `Yuv420P8` |
| `Nv21` | Y, interleaved Cr/Cb | `Yuv420P8` |
| `P010` | Y, interleaved Cb/Cr, ten high bits of little-endian words | `Yuv420P10` |
| `P016` | Y, interleaved Cb/Cr, little-endian words | `Yuv420P16` |

`Yuv420Repack` converts either way at the same precision. It preserves
the sample values, timing, fields, color metadata and pixel aspect ratio.
P010 padding bits are ignored on input and cleared on output. Planar
words store unsigned samples in the low bits in native byte order.

```csharp
Yuv420Repack unpack = new(nv12Format, VideoPixelFormat.Yuv420P8, allocator);
using VideoFrame planar = unpack.Apply(frame, cancellationToken);
Yuv420Repack pack = new(planar.Format, VideoPixelFormat.Nv12, allocator);
pack.Write(planar, destination, cancellationToken);
```

Reuse each converter for frames of the configured format. `Apply` borrows
the input and returns an owned frame. `Write` fills separate caller-owned
storage in the tight output layout. A failed or cancelled write can leave
partial data. `VideoPreparation` automatically unpacks two-plane frames
before field reconstruction, display orientation and scaling.

Use `PackedRgbWriter.Write` from Mediana.Processing to fill a display buffer
with a positive byte stride. The writer accepts the packed RGB orders below,
NV12, NV21 and eight-bit planar YCbCr without alpha. It preserves the
transfer function and primaries.
For YCbCr it replicates each chroma sample across its sampling block in the
same field and applies the resolved matrix and range. Supported matrices are
BT.601, BT.709, FCC, SMPTE 240M and BT.2020 non-constant luminance.
An explicit `sourceColor` overrides the matrix and range.

```csharp
PackedRgbWriter.Write(frame, destination, stride, PackedRgbLayout.Bgra32);
```

RGB24 and BGR24 discard alpha. RGBA, BGRA, ARGB and ABGR write straight
alpha, with 255 for opaque video. Use RGBX, BGRX, XRGB or XBGR to preserve
the X byte already in the destination. Input X bytes are ignored. Row
padding is untouched.
For color-managed output, convert to sRGB first and pack the resulting RGBA frame.

`SrgbConverter.Apply` from Mediana.Processing converts supported planar YUV, GBR and
packed RGBA to straight sRGB RGBA32. The YUV path supports full and limited range,
including BT.601, BT.709, both BT.2020 matrices, chromaticity-derived matrices,
YCgCo and its reversible variants, and SMPTE ST 2085. Reversible YCgCo uses its
declared coded bit depth to recover the original RGB precision.

Conversion uses linear-light primary transforms with adaptation to D65. SDR transfer
curves include Log100, Log316, IEC 61966-2-4, BT.1361 Extended and SMPTE ST 428-1.
BT.709 and SMPTE 240M signals use an ideal BT.1886 reference display. Extended
transfer curves retain encoded excursions through gamut conversion, and final samples
are clipped to the sRGB gamut. Alpha, time and sample aspect ratio are preserved.

Explicit `HdrToneMappingOptions` enable Hable tone mapping for PQ and HLG, including
ICtCp with BT.2020 primaries and IPT-C2 with PQ. See [HDR previews](hdr-previews.md).
The converter accepts an explicit source interpretation when color labels are missing.
The first weighted reference picture matches independent sRGB RGBA within one 8-bit
code per channel. The numerical definitions follow [ITU-T H.273](https://www.itu.int/rec/T-REC-H.273-202407-I/en),
[ITU H.264 Annex E](https://www.itu.int/rec/T-REC-H.264-202408-S/en),
[BT.1886](https://www.itu.int/rec/R-REC-BT.1886/en) and
[sRGB in CSS Color 4](https://www.w3.org/TR/css-color-4/#predefined-sRGB).

## Creating a PNG preview

The sample produces a preview fitted within 150×150 pixels from a container image
or the first video stream, opening the container and building its index once:

```sh
dotnet run --project samples/Mediana.Sample -c Release -- --preview tests/Mediana.Tests/Data/FrameRate/preview-hd.mp4 preview.png
```

It selects the midpoint of a declared duration longer than one second, otherwise
time zero. Target calculation uses integer clock ticks; `SeekAsync` restarts from a
validated access point and `ReadFrameAtOrAfterAsync` discards earlier pictures.
The selected frame remains owned by the caller after the decoding session closes.
Unknown duration selects time zero. The sample searches registered PNG/JPEG attachments
before picture tags, using signatures rather than names or MIME types. When no image
is recognized, it transfers the opened container to video decoding. Recognized image
decoding errors are returned without trying another image or a video frame.

`SdrPreviewColorPolicy` explicitly supplies missing SDR color labels and the sample
reports assumptions; declared color interpretation retains precedence. A known sample
aspect ratio and an orthogonal display transform remain required. A missing frame
fails explicitly. Target selection uses the declared duration without replacing it
with indexed coded length. [Ownership and complete preview checks](server-preview.md)
cover both paths.

MP4 `LinearMovie` maps original media timestamps through the supported edit list;
it does not clamp the first remaining PTS to zero or clip encoded samples to the
edit interval. For an edit beginning between picture boundaries, a selected
picture can therefore start after time zero. The [preview references](../tests/Mediana.Tests/Data/FrameRate/README.md)
check this distinction separately from the selected picture's pixels.
To align decoded video to the first picture inside the edit, set
[`MediaOpenOptions.AlignVideoToFirstFrame`](playback.md#video-edits-between-frames).
The packet timeline stays intact.

With a supported decoded frame and an allocation budget:

```csharp
VideoDisplayMatrix displayMatrix = session.Stream.DisplayMatrix
    ?? throw new NotSupportedException("A display interpretation is required.");
using VideoFrame preview = SrgbPreview.Fit(frame, displayMatrix, maximumWidth: 320, maximumHeight: 180, allocator);
using MediaBuffer png = PngEncoder.Encode(preview, allocator);
await output.WriteAsync(png.Memory, cancellationToken);
```

The additional namespaces are Mediana.Processing, Mediana.Codecs.Png and
Mediana.Core.Memory. Reference `Mediana.Codecs.Png`. The encoder returns owned PNG bytes and does not open files or streams.

SrgbPreview.Fit combines SDR conversion, aspect correction, orthogonal orientation
and nearest-neighbor fitting. Its output matches SrgbConverter.Apply followed by
DisplayResize.Fit; it converts only selected source pixels and allocates one
preview frame instead of an intermediate full-resolution RGB frame. It requires
known color and SAR, preserves time and straight alpha, and produces square-pixel
sRGB RGBA32. Applications can supply `unspecifiedSampleAspectRatio`, for example
`SampleAspectRatio.Square`. A ratio declared on the frame takes precedence. The
sample uses this combined path. Separate color conversion and
geometry operations remain available. The explicit-source-color overload accepts
an application interpretation while preserving the original frame metadata.

Preview export resolves missing SDR color labels and reports the chosen values
once per configured source format. Explicit decoder labels take precedence. Missing primaries or matrix
first use the declared matrix or primaries when available; otherwise SD storage
up to 1024x576 uses BT.601 (SMPTE 170M at up to 480 lines, BT.470BG above 480),
and larger storage uses BT.709. Missing SDR transfer uses BT.709; straight RGB
uses sRGB defaults. Missing planar-YUV chroma location uses left siting with a
warning. These are application interpretations of missing labels. Declared range,
chroma location and sample aspect ratio retain their decoder values. Raw
decoding exposes the source metadata. File and HLS encoding share
`VideoPreparationOptions.ColorResolver`. The default resolves missing YUV chroma siting while preserving
native colorimetry, including HDR labels. RGB-to-YUV conversion uses the SDR color
interpretation. Explicit `SourceColorInterpretation` takes precedence over a resolver.
CLI H.264 output explicitly selects YUV420P8 and warns once when source precision
is reduced. The library preserves source precision unless the caller selects a target format.
Preview export tone maps PQ/HLG by default. Set the relevant options' `ValidationMode`
to `MediaValidationMode.Strict` to disable automatic interpretation.

DisplayResize.Fit uses storage width times SAR and the storage height as the
unscaled display size, fits within the requested box without enlargement, rounds to
the nearest pixel and produces square pixels. It uses nearest-neighbor sampling,
preserves color and time, and requires known SAR or an explicit caller interpretation.
NearestNeighborResize.Apply instead resizes storage and preserves the original SAR.
The display-matrix overload supports the eight exact right-angle rotations and
reflections. It applies aspect correction before orientation and fits using the
final axes in a single sampling pass. Canvas translation is normalized to the
image's tight bounding rectangle; canvas padding is not added. Scaling, shear,
perspective and approximate rotations are rejected. The overload without a matrix
fits the stored raster without orientation. Neither operation maps edit lists.

`Yuv420AreaResizer` filters progressive, even-sized YUV420P8 video directly in its
three planes. `Create` selects exact smaller dimensions; `CreateFit` fits storage
into an even-sized box without enlargement. It adjusts known SAR to preserve exact
display aspect, and preserves unknown SAR, color, PTS and duration. Explicit chroma
location is required. All six positions follow H.264 Figure E-1; unspecified or
invalid positions fail rather than receiving an assumed interpretation.

```csharp
using Yuv420AreaResizer resizer = Yuv420AreaResizer.CreateFit(frame.Format, 640, 360, allocator);
using VideoFrame smaller = resizer.Apply(frame, cancellationToken);
```

Reference Mediana.Processing. Reuse one plan for frames with the same dimensions,
pixel format, SAR and color; calls and disposal must not overlap. The plan stores
allocator-budgeted integer sample ranges and creates one owned output buffer per
frame. Input row strides may include padding. Output survives plan/input disposal;
cancellation and allocation failure leave the plan reusable. The area filter
integrates stored sample values with repeated edges and one final integer rounding.
It does not perform linear-light filtering, orientation, color conversion or
upsampling. Six chroma-position cases and 30 complete decoded pictures match
[exact rational references](../tests/Mediana.Tests/Data/Resize/README.md).

PngEncoder accepts straight RGBA32 sRGB with known SAR. It writes non-interlaced
8-bit RGBA, an sRGB rendering intent and pHYs pixel dimensions, using BCL zlib
compression and unfiltered scanlines. Alpha is preserved. PNG framing and CRCs follow
the [PNG specification](https://www.w3.org/TR/png-3/). Encoding reserves a bounded
output array; the returned buffer exposes its actual encoded length while the
allocator counts the complete backing capacity. BCL compression workspace is outside
that budget. Adaptive encoding filters, other input pixel layouts and other encoding
color spaces are not implemented. Static PNG decoding supports standard color/depth
combinations, transparency and Adam7, with explicit color metadata and bounded
scanline storage; see the [PNG API](png.md).

The generated previews from the first and fourth weighted reference pictures were
read by an independent PNG decoder and compared with independent SDR-to-sRGB output.
All samples differed by at most one 8-bit code. The fourth picture was selected at
300 ms for a request at 250 ms. Both previews preserve the source display ratio
within integer-dimension rounding. The rotated MP4 also produces a 49×100 image
whose orientation, color and aspect match independent inspection and decoded
reference samples. Movie-to-media time mapping and broader display transforms
remain open; timestamps used here refer to the original media timeline.
The CABAC intra fixture also produces a 100×49 PNG from the picture at 600 ms
for a request at 450 ms, with all samples within one code of an independent
sRGB reference. All three CABAC P initialization fixtures select 500 ms for the
same request and produce 100×49 PNGs matching independent sRGB references within
one code per channel. The High CAVLC and CABAC 8x8 fixtures also select 500 ms and
produce square-pixel 100×50 PNGs within one code of their independent sRGB references.
Unit tests and Native AOT execute the same preview checks.

## Encoding H.264

`H264Encoder` accepts progressive, even-sized 8-bit planar YUV 4:2:0 and
writes Constrained Baseline AVC with CAVLC or Main profile AVC with CABAC.
Set `H264EncoderOptions.EntropyCoding` to `H264EntropyCoding.Cabac` to select Main.
IDR groups use a media-time interval. P pictures can copy or predict from the
preceding reconstruction or use Intra16 prediction when spatial prediction has
a lower estimated cost. Defaults are
QP26, a two-second IDR interval and a 16-pixel motion-search range. An explicit
zero interval selects all-IDR encoding. Input timing, SAR and source color are
preserved; output packet ownership and reconstructed storage are bounded.
Optional rate control adapts slice QP within a media-time packet budget.
Fixed-quantizer Fast CABAC can use one reordered non-reference B picture between
eligible anchors. See the [bidirectional timing contract](h264-encoding.md#bidirectional-prediction).
For Constrained Baseline, `H264EncoderOptions.ParallelSliceEncoding` allows
the encoder to divide each picture into two independent row slices. Both slices
share the picture's rate-control budget. The slice boundary affects prediction
and can change the output bytes and compression efficiency.
Private reconstruction storage is reused between pictures and rate-control
attempts, and released on input completion, reset, failure or disposal. Retained
output packets remain independent. See the measured
[reconstruction storage comparison](h264-reconstruction-storage.md) and the
[CABAC encoder reference](h264-cabac-encoding.md).

```sh
mediana -i input.mp4 output.ts --video-codec H264 --video-only --qp 26
mediana -i input.mp4 output.ts --video-codec H264 --video-only --video-bit-rate 1500000
```

The CLI overlaps decoding and encoding when more than one logical processor
is available. Library callers can select the same scheduling with
`VideoTranscodeOptions.BufferPreparedFrames`. The queues retain up to two
frames and eight encoded packets against the supplied allocator budget.
For fixed-quantizer Fast CABAC at the source geometry,
`VideoTranscodeOptions.ParallelVideoFrameCapacity` also allows a second encoder
to work on the next independently decodable GOP. The capacity bounds the total
number of queued and encoder-held input frames. Retained input frames count
against `VideoTranscodeOptions.Input.BufferBudgetBytes` and the shared allocator.

Optional `--width`/`--height` bounds apply YUV area filtering before encoding.
Use `H264VideoPlanner.Plan` with the oriented source geometry and exact output
frame rate to check a profile before encoding. For variable cadence, supply the
fastest output rate. A successful plan provides the expected storage size and
the bounds to pass to `VideoPreparationOptions.MaximumWidth` and
`MaximumHeight`, including for on-demand HLS. A rejected plan provides
`UnsupportedReason`.

`OpenVideoAsync`, preview stream selection, and `VideoTranscodeOptions.OmitAudio`
open MP4 for the selected video track. These operations only require codec
configuration for that track. Full container opening and probing still inspect
the original track configurations.

[HLS variants](hls-encoding.md) share video decoding and align IDRs with the
requested segment duration. See [H.264 contracts, algorithms and verification](h264-encoding.md)
for the public API, I/P and adaptive-rate verification, and performance measurements.

## H.264 benchmarks

The [December 1 measurements](performance/results/2026-12-01-h264/README.md)
compare Native AOT revision `47003aa3` with FFmpeg 6.1.1 and libx264
`veryfast` on one core. All 360 decoded frame hashes match. The CABAC
encode report records CPU time, peak RSS, output size and PSNR for both
encoders.

The [November 6 30-minute runs](performance/results/2026-11-06-expanded/README.md)
and [November 19 matched-size matrix](h264-encoding-matrix.md) document their
own source revisions and inputs.

## Inspecting streams and metadata

`MediaEngine.ProbeAsync(source)` returns container identity, nullable declared
duration and an immutable snapshot of encoded streams through the same registered
readers as decoding. It needs no decoder registrations, does not iterate packets,
and releases reader buffers before returning. Random access preserves the source
cursor; sequential input consumes its opening headers. The source remains owned
by the caller. Existing probe and buffer limits apply.

```sh
mediana probe input.bin
```

Content selects the reader, including for renamed files. WAVE/AIFF frame counts,
FLAC STREAMINFO, MP3 Xing/Info frame counts and MP4 movie headers supply declared
duration in its original time base. For a seekable MP3 without a frame count, probe
uses the complete chain of frame headers. Other missing durations stay unknown.
MP3 duration includes coded delay and
padding, and MP4 movie duration need not equal the last presented timestamp.
Headers and decoder configuration are inspected; this is not a complete file
validation, a packet index export or a cover-art API. The existing
format-specific probe commands provide their additional diagnostics.

`MediaInfo.Metadata` provides a common immutable tree of namespaced, typed
properties for containers, images and documents. Child scopes retain pages,
components, encoding configurations and Exif directories. New native properties
do not require new fields in the shared model. The CLI prints this tree through
one formatter and reports encoded size when the source supplies it. HEIF exposes
brands, coded configurations, grids, transformations and color declarations;
JPEG and PNG use the same Exif reader. PDF exposes each page's dimensions and
rotation, SVG its root attributes, and TGS/Lottie its composition timing.

`ContainerInfo.Tags` exposes immutable header text without changing native keys.
ID3v2 frames use namespace `id3v2`; FLAC Vorbis comments use `vorbis`; MP4 text
items keep their native `mdir`, `mdta` or freeform namespace. Repeated names,
value groups, file order, original spelling, custom descriptions and opaque MP4
locale IDs are preserved. Application naming, case matching and normalization
remain with the consumer. `null` means the reader does not expose header text
(currently WAVE/AIFF); an empty list means none was found in the inspected
supported structures. MP3 trailing ID3v1, binary MP4 track/disc values, cover bytes
and unimplemented tag structures are outside this text view. Format-specific APIs
retain their additional metadata and binary access.

The generic CLI probe prints these tags as quoted, escaped text; each value group
is a JSON array. Embedded newlines and terminal controls cannot create extra
output lines. Reading tags reuses the opening parse and does not scan audio or
video packets. Container metadata byte/count limits still apply.
Native MP3/FLAC/MP4 readers build this common snapshot once, at the first metadata
access; plain packet copying and decoding do not project unused text tags.
Delayed access still uses opening header declarations, including after EOF and
reader disposal, and retains no media-buffer lease.

Register `IStreamMetadataReader` modules with
`MediaEngineBuilder.AddStreamMetadataReader` to inspect codec configuration during
`ProbeAsync`. The immutable `MediaInfo.StreamMetadata` dictionary uses actual
stream indices and contains typed `AudioStreamMetadata` and `VideoStreamMetadata`.
Audio metadata reports sample rate, channel count, nullable sample precision and
nullable explicit channel order. Encoded
`Streams` retain their original configuration. There is at most one metadata
reader per codec identifier; missing entries mean no reader was registered or
its configuration is unsupported. Malformed configuration throws, and media-kind
mismatches are rejected. Readers perform no I/O, create no decoder and must support
concurrent independent probes.

`PcmStreamMetadataReader`, `AiffPcmStreamMetadataReader`,
`FlacStreamMetadataReader`, `Mp3StreamMetadataReader` and
`AacStreamMetadataReader` reuse the codec configuration parsers. PCM reports
valid sample precision separately from storage width and retains explicit channel
order. FLAC reports STREAMINFO precision without interpreting channel-layout
comment overrides. Lossy MP3/AAC precision and unestablished channel order remain
unknown. AAC-LC indexed multichannel headers can be inspected independently of
decoder support for the sample rate. Unsupported AAC profiles or PCM representations
remain unavailable; opening configuration is not proof of whole-file consistency.
The generic CLI probe registers these readers and prints known audio parameters.
Average VBR bit rate and stream-level tags are not yet exposed through this
metadata view. Audio header checks cover 30 real WAVE, AIFF, FLAC,
MP3 and AAC inputs, including MP4 audio tracks and AAC 5.1.
These checks pass in managed .NET and Linux Native AOT.

`H264StreamMetadataReader` reads all SPS descriptions in the opening AVC
configuration, with bounded configuration/parameter-set bytes and no decoded
surface allocation. It exposes each SPS as `H264SequenceMetadata` through
`VideoStreamMetadata.Configurations`: visible cropped sample dimensions, chroma
sampling, luma/chroma precision, declared sample aspect ratio and colorimetry.
These dimensions do not apply pixel aspect ratio or container rotation. Native
SPS identifiers, profile/constraints/level, coded dimensions, crop offsets,
frame/field flags, raw color codes and nullable VUI clock declarations remain
available. Clock declarations are not an average frame rate. Missing syntax
uses H.264 inference rules; unknown color codes remain available in the native
properties even when the common color enum is unspecified.

No opening SPS is implicitly treated as active. `IsProgressive` is true when
`frame_mbs_only_flag` establishes progressive coding; false syntax permits both
frames and fields, so the common scan property stays unknown. A common chroma
location is assigned only for progressive 4:2:0 with matching top/bottom field
locations. Initial configurations do not describe every later in-band change.
The reader validates AVC configuration bounds and PPS identifiers/references,
without parsing complete PPS reconstruction syntax. Unsupported SPS profiles
return no metadata; malformed supported syntax throws.

The generic CLI probe prints all opening video descriptions through this reader.
Common `CodecProfileInfo` descriptions expose H.264 profile/level names per SPS
and AAC-LC profiles without decoder creation. Numeric H.264 declarations remain
available. See [codec profile metadata](codec-profiles.md) for constraint
variants, level 1b and unknown-level behavior.
Metadata availability is independent of decoding support: independent header
checks cover eleven real AVC inputs, including 10-bit, 4:2:2, 4:4:4, interlaced,
8K, cropped and rotated files. They pass with a 32 KiB media-buffer budget in
managed .NET and Linux Native AOT without decoder registration. These checks do
not expand the decoder's supported pixel formats, resolution or field coding.

The CLI uses the same registered container probes as audio/video decoding.
`MediaEngine.OpenContainerAsync` opens a `ContainerSession` of encoded packets
without a decoder; the session borrows the source and owns its reader, replay
buffer and read budget. Adding a container registers its reader factory; the
command does not choose readers by filename or try parsers in sequence.

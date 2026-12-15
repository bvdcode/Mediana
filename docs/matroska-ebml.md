# Matroska reader and writer

For declarations and isolated video seeks, [open a deferred index](hls-vod.md#deferred-input-indexes)
with `MatroskaReader.OpenSeekIndexAsync`. It retains top-level cluster boundaries and
uses [Cues](https://www.rfc-editor.org/rfc/rfc9559#section-22) when available.
Without a usable entry, the directory searches and caches cluster timestamps.
Video windows expand to cover missing preroll or an incomplete interval.
A non-unit track time scale requires full indexing. Unknown-size clusters and
checksum verification can require additional reads during opening.

Register `MatroskaReaderFactory` with `MediaEngineBuilder` to read a Matroska or WebM
Segment. For known-length random-access sources the factory opens `MatroskaReader`
and builds an index for seeking and packet ranges. For a sequential source or a
source of unknown length it opens `MatroskaSequentialReader`.

## Sequential input

Use a sequential source for a network body or pipe. For a seekable file, the
factory option `new MatroskaReadOptions { Sequential = true }` requests the same
single pass. Direct calls to `MatroskaReader.OpenAsync` always request an index.

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new MatroskaReaderFactory())
    .Build();
await using StreamByteSource source = new(input, leaveOpen: true);
await using ContainerSession session = await engine.OpenContainerAsync(source, cancellationToken: token);
while (await session.ReadPacketAsync(token) is MediaPacket packet)
{
    using (packet)
    {
        await ConsumeAsync(packet, token);
    }
}
```

Both modes return owned packets. The forward reader retains a window and
grows it as data arrives for a larger metadata element, BlockGroup or SimpleBlock.
It does not buffer an entire Cluster. A retained packet keeps its backing
window charged to the allocator until disposal. The input must supply Info and
Tracks before the first Cluster and Timestamp before the first block of each
Cluster. Segment and Cluster may have unknown sizes. EOF inside a declared
extent is an error. A failed read that has started consuming bytes is terminal.

Opening metadata covers declarations preceding the first Cluster. The reader
does not expose attachments, update tags between clusters or accept repeated
Info and Tracks. One segment is read. A block must fit in an addressable buffer.
Complete media checksum verification requires indexed opening. Both modes
check metadata checksums during parsing.

For MPEG Layer II or III the sequential reader reads through the first audio
frame of each such track to determine its configuration. It retains the
intervening packets in storage order and delivers them once, including any
MP3 discard padding. Retained windows count against the buffer budget. A late
first frame can increase opening latency and memory use. An empty MPEG audio
track cannot supply a configuration.

Sequential packets preserve storage order and use the block clock, track
scale, codec delay and known frame periods. Audio uses sample counts and
discard padding, including laces. Video presentation sorting, whole-track
cadence recovery and indexed timing are available on the indexed reader.
`CanReadPacketsAt` is false in sequential mode. Packet counts and payload totals
are unavailable. See the [packet reading comparison](performance/results/2026-12-15-webm-index/README.md).

## WebM and Matroska recording

Register the output format separately from the input reader. The same writer
API accepts a seekable file at its end or a forward-only stream.

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new MatroskaReaderFactory())
    .AddContainer(new OggReaderFactory())
    .AddContainerWriter(new WebmWriterFactory())
    .AddContainerWriter(new MatroskaWriterFactory())
    .Build();

await engine.RemuxAsync(source, destination, "webm", allocator,
    cancellationToken: cancellationToken);
```

`WebmWriterFactory` accepts progressive VP8, VP9 and AV1 video and compressed
Opus and Vorbis audio. `MatroskaWriterFactory` uses the format ID `matroska`
and also accepts FFV1 v3. Use `streamIndices` to select compatible tracks.
Each selected track needs at least one packet. Remuxing transfers the coded
streams and their supported configuration. Tags, attachments, chapters,
subtitles, display transforms and arbitrary block additions are outside
this path. A camera can feed a writer without an input container.

```csharp
using Vp8Encoder encoder = new Vp8EncoderFactory(32, 30)
    .Create(format, timeBase, allocator);
await using IContainerWriter writer = engine.CreateContainerWriter(
    "webm", destination, [encoder.Stream], allocator);
foreach (VideoFrame frame in frames)
{
    encoder.TrySend(frame, cancellationToken);
    using MediaPacket packet = encoder.Receive(cancellationToken).Value;
    await writer.WritePacketAsync(packet, cancellationToken);
}
encoder.CompleteInput();
await writer.CompleteAsync(cancellationToken);
```

Use the [VP8 input contract](vp8.md#encoding) for camera frames. To combine
video and audio, pass both stream declarations with distinct indices and
supply packets interleaved in presentation order. The writer retains leases
during the codec delay window. A single track writes directly. The first
video packet must be independently decodable. VP8 and VP9 alpha tracks use
one coded alpha plane in BlockAdditional 1. Keyframe cues require independent
color and alpha. Opus uses the header pre-skip and 80 ms seek pre-roll.
Trailing audio padding is carried in DiscardPadding.

WebM uses millisecond block times. A declared default video interval travels
with the stream in nanoseconds. Copying preserves original block timestamps
when the input reader has recovered a more precise sample clock or picture
cadence. Retiming a packet to a different presentation time replaces its
original clock. Explicit durations can recover a regular cadence only if
their rounded endpoints match the declared period and the blocks meet
without gaps or overlaps.

On seekable output, completion writes Cues, fills SeekHead and closes the
last Cluster and Segment. Duration is stored when the final extent is known.
On forward-only output, Segment and Cluster sizes stay open and there are
no index patches. The writer leaves the stream open. The caller controls
flushing and disposal of the destination. Reading a growing source is
separate from recording to one.

[WebM container guidelines](https://www.webmproject.org/docs/container/) ·
[Matroska blocks and timing](https://www.rfc-editor.org/rfc/rfc9559.html#section-10) ·
[Codec mappings](https://www.matroska.org/technical/codec_specs.html) ·
[Opus in Matroska](https://wiki.xiph.org/MatroskaOpus) ·
[Measurements and playback checks](performance/results/2026-12-15-webm/README.md)

## FFV1 video

Native `V_FFV1` tracks use the coded dimensions from `Video` and the
configuration record from `CodecPrivate`. Register `Ffv1DecoderFactory` from
`Mediana.Codecs.Ffv1` to decode supported FFV1 frames and seek to independently
decodable pictures. The mapping is defined in
[RFC 9043 section 4.3.3.4](https://www.rfc-editor.org/rfc/rfc9043.html#section-4.3.3.4).

Video for Windows tracks with the `FFV1` or `ffv1` compression tag use the
same decoder. The little-endian `BITMAPINFOHEADER` in `CodecPrivate` declares
the coded geometry and precedes the FFV1 configuration bytes. Geometry must
agree with the Matroska `Video` settings. Versions 0 and 1 carry their
parameters in-band and can have an empty configuration after the bitmap
header. Matroska keeps the original CodecID in `MatroskaTrackInfo` and exposes
the normalized FFV1 configuration and FourCC in `Stream`.
[Matroska Video for Windows mapping](https://www.matroska.org/technical/codec_specs.html#v_msvfwfourcc)

`MatroskaWriterFactory` accepts a progressive FFV1 version 3 track
produced by `Ffv1EncoderFactory`. Set up the encoder with the input `VideoFormat`
and clock, pass its `Stream` declaration to the writer, and transfer each
encoded `MediaPacket` with `WritePacketAsync`. The encoder supports lossless
8-bit planar 4:2:0, 4:2:2, 4:4:4 and 4:1:1 with checksummed slices.

Each FFV1 packet
must declare an independent picture, a nonnegative increasing presentation
time and a positive duration. Matroska with FFV1 uses nanosecond precision.
On a seekable output `CompleteAsync` writes Cues
and fills in the SeekHead position, duration and finite Segment size. Packet
payloads are written directly, and the shared allocator accounts for the
growing cue table. The writer leaves the destination open. A partial I/O
failure faults the writer.

## Public API and resource bounds

The reader exposes common `ContainerInfo` and immutable native `SegmentInfo`,
`Tracks` and `Attachments` snapshots. Native positive track numbers remain distinct from zero-based
stream indices. Packet counts and payload totals describe the complete index;
nonempty tracks have no inferred decode duration, average bitrate or frame rate.
Declared floating-point duration is converted to nearest-even nanoseconds with
exact binary arithmetic. Native duration and date nanoseconds remain available.
Common calendar dates round to the nearest-even 100-nanosecond tick.

Indexed reads preserve the physical-order cursor. Seeking scans index metadata in
stored decode order, without reading payloads; video sessions validate candidate
access points with their codec before restarting. PTS ordering is not assumed to
match packet order. DTS remains unknown.

`MatroskaReadOptions` bounds the document header, cumulative Info/Tracks payloads
and attachment declarations, index storage, visited elements, tracks, attached
files, text, configurations, blocks and frames. Attachment payload bytes are
excluded from the metadata byte limit and have a separate read size limit.
Each metadata/indexing pass shares its element budget with Segment traversal,
including lookahead needed to find the end of unknown-sized Clusters.
The borrowed source remains open on failure and disposal. Retained packets and
metadata remain valid after reader disposal; canceled packet reads do not advance
the cursor. Overlapping reader operations and disposal are rejected.

EBML and inspected Info/Tracks metadata CRCs are checked. `VerifyMediaChecksums`
also checks Segment, Cluster and attachment CRCs, which reads their complete
covered payloads. Identically
encoded recurring Info/Tracks elements are accepted within the cumulative byte
limit. Differently encoded recurrences are explicitly unsupported.

Unknown codecs, transformed tracks and video presentation settings that cannot
be represented retain their native CodecID, CodecPrivate and
`MatroskaStreamFormats.StoredFrames` representation. This representation does not
claim decoder-ready access units. Cropping, projection, interlaced/stereo/alpha
presentation and incompatible precision/subsampling declarations are not normalized
to the progressive AVC representation. Native scalar Colour declarations retain
CICP codes, range, chroma siting, precision, subsampling and light-level values;
specified color labels and chroma axes resolve over codec labels. Unsupported
registered codes fail interpretation. Mastering and projection payloads are not
fully interpreted, and chapters and Tags are not exposed yet.

CLI preview positions use MP4 movie time, including a supported linear edit list;
Matroska positions use the normalized Segment clock. Stream-copy to MPEG-TS still
requires representable video metadata and explicit PTS/DTS. The reader does not
fabricate decode timestamps to satisfy a writer.

## Attached files

`IContainerAttachmentReader` exposes attached files in storage order, independently
of timed streams and picture tags. `ContainerSession.Attachments` returns the same
declarations; null indicates an unavailable capability, while an empty list means
no attachments. Matroska preserves FileUID, filename, media type and description
under [RFC 9559 section 5.1.6](https://www.rfc-editor.org/rfc/rfc9559.html#section-5.1.6).
The filename remains metadata and is never used to choose an output path.

Opening indexes FileData ranges with bounded header lookahead. Payloads are read
on request into one allocator-owned buffer, with no second payload copy.
`ReadAttachmentAsync` preserves packet cursors; the returned lease survives reader
and session disposal. Sizes use `long`, allowing declarations beyond the maximum
single-buffer read. `MaxAttachments`, `MaxAttachmentBytes`, aggregate metadata/text
limits and the common allocator budget apply independently.

```sh
mediana attachment input.mkv cover.png --index 0
```

This command writes original bytes to the explicit destination and uses the shared
overwrite policy. It does not select cover art, decode an image or execute attached
files. Such selection belongs to the caller. FFmpeg 6.1.1 represents recognized
image attachments as `attached_pic` video streams; Mediana retains native
attachments separately. This distinction follows the
[FFmpeg Matroska demuxer](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavformat/matroskadec.c#L3116-L3154)
and explains differing stream counts for the attached PNG reference.

## Codec configuration and packet ownership

Codec mapping follows the official
[Matroska codec mappings](https://www.matroska.org/technical/codec_specs.html).
AVC retains its AVCDecoderConfigurationRecord and length-prefixed pictures; AAC
retains AudioSpecificConfig and raw data blocks. MP2 and MP3 have no native initialization.
The reader derives the MPEG audio configuration from the first frame and exposes
sample-count timing for each packet, including frames within a lace. Required Audio/Video masters,
configuration extents and independent per-track and cumulative configuration byte
limits are checked. Configuration snapshots survive source and workspace lifetimes.
Container code depends on Formats and Core contracts, without decoder references.

For Layer III, signed [DiscardPadding](https://www.rfc-editor.org/rfc/rfc9559.html#section-5.1.3.5.7)
is converted to samples across the block's frames. Affected packets carry
`AudioPacketPadding` side data. Positive counts trim the end and negative
counts trim the beginning. The packet keeps its coded duration.
`GetPresentationDuration` reports the retained interval. The decoder processes
the complete frame for reservoir continuity and publishes only the retained PCM.

Opus uses the stored OpusHead and a 48 kHz sample clock. The packet index reads
up to two TOC bytes per packet for exact sample counts and laced timestamps.
CodecDelay sets the coded timeline origin, and the decoder applies OpusHead
pre-skip. Positive DiscardPadding trims the end of a block, including laced
packets. Indexed restart honours the track's SeekPreRoll. Audio track settings
provide sample rate, channel count and declared precision to the common probe
when codec-derived metadata is unavailable.

FLAC's CodecPrivate contains the native marker and metadata block sequence.
The container passes STREAMINFO and one complete frame per packet to the FLAC
decoder. Indexed sample counts come from frame headers, and decoding retains
the Matroska presentation timeline.

Vorbis uses the Xiph-laced identification, comment and setup headers from
CodecPrivate. The index calculates output sample counts from consecutive block
sizes and retains the first packet for overlap priming. Positive DiscardPadding
can shorten the last decoded portion of a block.

AC-3 and E-AC-3 use the mapping's empty initialization and individual syncframes.
`A_EAC3` exposes `StreamFormats.Eac3Syncframe`: independent and dependent packets
retain their original payload boundaries. Only independent packets advance the
programme sample clock and qualify as restart points. Dependent packets carry the
same programme interval, while their indexed presentation duration is zero so
they do not count the audio twice. The decoder assembles each synchronized frame
set using retained original payload leases and writes directly into the final
rendered channel layout.

The index parses eight header bytes per AC-3/E-AC-3 frame and up to four
additional bytes per member of the opening E-AC-3 frame set. The opening frame
set establishes exact rendered channel order, including dependent replacement
and extension up to 16 channels; container-provided stream metadata is available
without instantiating a decoder. Subsequent indexed timing, metadata and seek
queries perform no source reads. Invalid substream order, changed dependent
counts and inconsistent sampling or declared channel counts are rejected.

Laced syncframes retain exact PCM sample periods. An explicit total BlockDuration
clips every member of the final synchronized frame set, preserving identical
presentation extents across all rendered channels. Verification covers laced and
separate-block 8/16-channel programmes, bounded opening reads, independent PCM
references, indexed recovery, clipped tails and resource cleanup.

The packet source borrows its completed index and random-access input. The input
must remain unchanged while the reader is open. The block parser releases its
workspace when indexing finishes. Each returned packet owns one payload
allocation. An empty payload retains a one-byte backing allocation.
Retained packets survive reader and index disposal. Independent per-track reads
leave the physical-order cursor unchanged, and a failed or canceled read can be
retried without advancing it. Overlapping operations are rejected.

Known codec sample periods establish contiguous lace offsets before a single
nanosecond rounding; otherwise an explicit DefaultDuration can establish them.
Without either fact, later lace PTS values remain unknown. A nonlaced BlockDuration
is converted from Track Ticks. A total laced BlockDuration is not divided into
guessed equal frame durations. DTS remains unknown. MP3 packets must retain their
opening sampling format and contain one complete Layer III frame.

`MatroskaTrackInfo` exposes the declared maximum BlockAddID and track mappings,
including the registered type, name and extra data. Read the original bytes of
each `BlockAdditional` from `MediaPacket` side data with
`MatroskaBlockAdditional.GetKind(id)`. The side data belongs to the first packet
of a laced block. Its payload is read on demand through the media allocator, so
seeking and opening the index do not load additions unless checksum verification
requires the bytes. The codec or caller interprets the side data.
For a track declaring `AlphaMode=1`, BlockAddID 1 is also available through
the common `EncodedAlphaPlane.Kind`. Both side-data entries share the same
backing allocation. Compatible mode accepts BlockAddID 1 with a warning when
the alpha track has no nonzero `MaxBlockAdditionID`.
For VP9 in WebM, compatible mode also accepts the defined ITU-T T.35
BlockAddID 4 when the track has no positive maximum. The original bytes are
available as `MatroskaBlockAdditional.GetKind(4)` on the packet. The first
recovered packet on each track reports the missing declaration.
[WebM BlockAddID](https://www.webmproject.org/docs/container/#BlockAddID)

Invisible frames, codec state changes and other nonzero DiscardPadding modes
require additional packet semantics. Native index metadata preserves these
declarations.
ContentEncodings, TrackOperation and unmapped codecs retain native stored frames.
They require a compatible decoder/adapter before decoding or normalized stream copy.
Color labels and representable aspect ratios are passed to the common video
contracts; unsupported presentation settings remain native declarations.

## Format rules

The implementation follows [RFC 8794](https://www.rfc-editor.org/rfc/rfc8794),
with the Element ID update in [RFC 9559, section 4.2](https://www.rfc-editor.org/rfc/rfc9559#section-4.2).
Matroska's one-byte ID `0x80` is valid. IDs retain their marker, use the shortest
valid encoding and reject reserved all-one values. Data sizes accept padded
encodings and represent the all-one sentinel as an unknown extent. Schema-level
parsing must resolve where an unknown-sized master ends.

Unsigned and signed values accept zero through eight bytes. Empty numeric
values use an explicit schema default supplied by the caller. Four- and
eight-byte IEEE floating-point values preserve signed zero and nonfinite values;
field-specific range restrictions belong to the corresponding schema reader.
String values require printable ASCII or valid UTF-8 before their first null
terminator. Following bytes are ignored as specified in RFC 8794, section 13.

The document header applies schema defaults, rejects duplicate scalar fields
and requires `DocType` to be `matroska`. Minimum reader versions must be supported
and cannot exceed their writer versions. A higher writer version alone does not
reject a file with a supported minimum reader version. Known-size unknown fields
are skipped; document-type extensions are explicitly unsupported.

`EBMLMaxIDLength` must be four and `EBMLMaxSizeLength` must be between one and
eight. Those declarations apply to the body, rather than restricting the header's
own size encodings. An optional header CRC must appear first, contain exactly
four bytes and match the remaining header payload using IEEE CRC-32 with
little-endian storage. PNG and Matroska share the same checksum calculation;
each format retains its own byte order and checksum coverage.

## Segment boundaries

The structure reader requires a known-length random-access source. It skips
bounded root-level padding, reads the Segment and returns its children as
offset/length descriptors. Only Segment and Cluster may have unknown lengths.
An unknown-sized Cluster ends at the next recognized schema sibling, its parent
boundary or end of input. Globals remain within the Cluster and do not terminate
it. Block payloads are skipped by their declared extents, so bytes resembling
element IDs inside a block are not interpreted as structural boundaries.

Unsupported concatenated Matroska documents are rejected rather than silently
dropping later documents. Structural traversal establishes extents; it does not
validate packet contents, all body CRCs or track-level requirements.

## Block framing

Block and SimpleBlock framing preserves the native track number, signed 16-bit
relative timestamp and raw flags. Track-number VINTs and lace-size VINTs use
their complete numeric range; an all-one value is not an unknown-size sentinel
in those fields. Reserved flag bits must be zero. SimpleBlock key flags are
retained; a BlockGroup's random-access status requires its ReferenceBlock data.

The reader supports no lacing, Xiph lacing, EBML lacing and fixed-size lacing.
It splits each block into exact source ranges, including all 256 possible laced
frames. Xiph lengths retain their terminating zero when a size is divisible by
255. EBML differences use their width-dependent signed bias. Negative sizes,
inconsistent fixed lengths, truncated headers and frames extending outside the
block are rejected. Frame bytes and header bytes have independent supplied limits.

The block reader uses 3,328 bytes for a 256-byte input cache and frame ranges,
plus up to 20 bytes for a split codec prefix. It allocates no complete encoded
frame during framing. The current ranges remain
available until the next read; failure or cancellation makes an incomplete layout
unavailable. Operations, range access and disposal are sequential, and the source
remains borrowed.

The stored block timestamp applies to the first laced frame. Subsequent frames
need track or codec timing as specified by RFC 9559, section 10.3.5. Framing alone
does not assign those timestamps, infer DTS, validate codec payloads or construct
the complete media packet index.

## Segment and track metadata

Info reading preserves the native TimestampScale and floating-point Duration in
Segment Ticks. Dates retain signed nanoseconds relative to 2001-01-01. UUIDs keep
their network byte order, and linked Segment identities remain explicit. These
declarations do not establish a complete packet timeline or coded duration.

Tracks retain declaration order, native number and UID, codec identifier, flags,
language declarations and name. Track timing retains TimestampScale,
DefaultDuration, CodecDelay and SeekPreRoll in their declared units. Native track
numbers do not become public zero-based stream indices at this layer. Unknown
track types and codec identifiers remain explicit values.

Audio and video settings resolve schema defaults after reading the relevant
fields. An empty OutputSamplingFrequency uses SamplingFrequency regardless of
field order. Pixel-unit display dimensions default to dimensions after cropping;
other display units have no implicit dimensions. Invalid crops are rejected
without overflowing unsigned coordinate arithmetic.

CodecPrivate, ContentEncodings, TrackOperation and Projection retain source
extents during structural parsing. Colour scalar fields are parsed within the
same element budget. MasteringMetadata retains a presence flag; its floating-point
payload is not interpreted. CodecPrivate is copied into bounded immutable stream
configuration snapshots when constructing the public reader.

CRCs on metadata masters being read are verified in 4 KiB chunks using IEEE
CRC-32 and little-endian stored values. A present parent CRC reads all covered
bytes, including deferred payloads. CRC must be the first child and contain four
bytes. The metadata reader uses a 4 KiB scratch buffer and space for a
12-byte EBML header. Cluster reads initially request the common block framing
and the necessary codec prefix, extending the read for wide EBML sizes. Longer text uses
a temporary quota-backed buffer.
Track count, recognized text bytes and traversed metadata elements have supplied
limits accumulated across that reader's lifetime. Returned strings and metadata
objects are separate from the media-byte quota.

## Native packet index

The index retains physical block order and provides independent per-track packet
lookup. Native track numbers map to metadata declaration order; they need not be
contiguous or begin at one. Per-track packet counts and encoded payload byte
totals exclude lace headers.

When Tracks precedes the first Cluster, opening indexes blocks during
Segment traversal. Unknown-sized Clusters end at the next schema boundary.
Explicit checksum verification may require additional reads of the covered
data. With late Tracks, the reader revisits only the earlier Cluster region
once the declarations are available.

The reader extracts VP8 and VP9 visibility from each frame while its block
prefix is available. For VP9 it checks the trailing marker and reads the
candidate superframe index and member flags when present. Only hidden packet
numbers occupy extra index entries, charged to `MaxIndexBytes`. Building the
display timeline makes no further source reads.

The block pass also builds exact audio sample counts. The element header
window supplies block framing and the beginning of the first packet. Longer
headers and subsequent laced packets require only the missing bytes of the
codec prefix. The reader derives the first MP3 configuration, Vorbis overlap
and E-AC-3 programme layout during this pass. After all Cluster timestamps
are known, audio clock normalization uses only the in-memory index.

Each indexed block records its payload start and end. Single frames and fixed
laces need no per-frame byte ranges. Xiph and EBML laces share a paged table of
64-bit offsets, one for each internal boundary. A lace of N frames adds N−1
entries, including repeated offsets for empty frames. The table shares
`MaxIndexBytes` and the media allocator with the other index pages.

After opening, `GetPacketSizeAsync` performs no I/O and returns null for an
entry requiring unsupported packet semantics. `ReadPacketRangeAtAsync` and
`ReadPacketPrefixAtAsync` read only the requested payload bytes up to the end
of that frame. Empty ranges require no read. Neither operation changes the
sequential cursor. Packet reads, codec initialization and presentation timing
use the same indexed ranges without parsing block headers again.

Each Cluster retains its native unsigned timestamp once. Blocks retain signed
relative timestamps, raw flags and dependency presence. The Timestamp may follow
the blocks; a missing or repeated Timestamp rejects the Cluster. These native
values do not invent DTS, later laced-frame PTS or whole-stream decode duration.
The clock converter below resolves supplied native clocks; the packet reader adds
only offsets and durations established by supported codec or track declarations.

BlockGroup parsing preserves explicit BlockDuration, signed DiscardPadding,
ReferencePriority and deferred CodecState/BlockAdditions extents. ReferenceBlock
values determine dependency presence; a zero reference must be the only reference.
BlockGroup requires exactly one Block and rejects duplicate singleton fields.
A track with DefaultDuration requires BlockDuration in its BlockGroups, as
specified in [RFC 9559, section 5.1.3.5.3](https://www.rfc-editor.org/rfc/rfc9559.html#section-5.1.3.5.3).
Compatible mode accepts an omitted BlockDuration with a warning and uses the
available codec or track period. It also accepts a misplaced SimpleBlock
key-frame flag inside a BlockGroup with a warning. The block index retains the
raw flags and determines dependencies from ReferenceBlock. Undeclared track
numbers and lacing forbidden by the track reject explicitly.
[RFC 9559, sections 10.1 and 10.2](https://www.rfc-editor.org/rfc/rfc9559.html#section-10.1)

Allocator-backed pages share an index byte limit. Pages grow to a bounded size
without copying earlier entries, and BlockGroup extensions use a separate sparse
table. Audio timing entries share this budget. Index construction additionally
uses 7,448 to 7,484 reusable media bytes depending on the codec prefixes. Block
count, per-track packet count, header size, frame size and traversed element count
have supplied limits. Failed or canceled construction releases all index pages;
a completed index retains its pages until disposal and borrows the input source.

Cluster checksum verification is an explicit public read option. CRC
placement and size remain validated in either mode. BlockGroup metadata CRCs are
verified by the metadata reader. Verifying a present Cluster checksum streams all
covered encoded bytes; indexing without that verification avoids the full scan.

## Packet clocks

The internal clock converter evaluates the RFC 9559 block timestamp expression:
`(cluster + relative * track_scale) * timestamp_scale - codec_delay`.
The Cluster timestamp is not multiplied by the track scale. CodecDelay is
subtracted in nanoseconds and negative presentation times remain representable.
DefaultDuration and SeekPreRoll do not change this first-frame timestamp.

Common clock results use nanoseconds. Following RFC 9559, section 11.3, fractional
results round to the nearest nanosecond; Mediana chooses the even integer at a
tie. IEEE 754 track scales are interpreted exactly, without floating-point
arithmetic on timestamps. A supplied contiguous-frame offset retains its exact
media time until the complete expression is rounded once. Repeatedly adding
rounded frame durations would accumulate error and is not used.

The usual unit track scale uses Int128 arithmetic. Other positive finite scales
use an exact BigInteger ratio, including subnormal values. A result outside the
signed 64-bit nanosecond range rejects explicitly. Large native values can cancel
against CodecDelay before that range check; they are not first converted to
double or narrowed to signed 64-bit ticks.

The converter does not infer later laced-frame offsets or synthesize DTS. Known
offsets must come from track or codec facts. Raw BlockDuration values have a
separate conversion using Track Ticks, preserving their distinction from the
nanosecond DefaultDuration and DiscardPadding fields.

## Bounds and ownership

The element reader borrows a random-access source and leaves its sequential
cursor untouched. Its reusable header window is charged to the common
media allocator and released on disposal. It reads within the supplied parent
boundary and known input length, validates fragmented read counts and checks
header and payload extents before constructing an element. A large declared
payload does not cause a payload allocation.

Document-header payload allocation is bounded by a supplied byte limit. The
12-byte scratch buffer is released before allocating that payload. Successful,
failed and canceled header reads release their media bytes and leave the source
open. Segment traversal reuses twelve media bytes regardless of declared payload
size, including a tested virtual one-terabyte extent.

The buffer quota covers media bytes; object and asynchronous I/O overhead are
separate. Header reading does not inspect an entire payload or establish its
codec validity. Operations and disposal are sequential.

## Verification

The tests cover all eight VINT widths, reserved/canonical ID boundaries, padded
sizes, unknown extents, 2,048 signed/unsigned input patterns and normative string
termination. Reader tests cover every incomplete prefix of a maximum-width
header, nested boundaries, offsets at the address limit, oversized declarations,
invalid source counts, cancellation during an asynchronous read, reuse, quota
rejection and independent source lifetime.

Header tests cover defaults, empty numeric values, duplicates, version ordering,
supported minimum versions, padded size encodings, unknown fields, CRC byte order,
truncation and cancellation during both header-prefix and payload reads. Segment
tests exercise all eight recognized sibling types, known/unknown parents, globals,
embedded false IDs, invalid unknown extents, trailing data and cancellation/reuse.

An independently muxed AVC/AAC file with a PNG attachment provides exact header
facts and all nine Segment child extents. The same descriptors are checked after
changing its Segment and both Clusters to unknown-size encodings. Independent
full decoding of those two fixture variants preserves all 84 video/audio frame
records, timestamps and decoded hashes. The public engine also decodes the original
MKV through the registered reader and existing AVC/AAC modules.

Block tests check the signed timestamp limits, every track-number VINT width,
all-one numeric VINTs, empty frame ranges, maximum lace counts, eight-byte
differences across cache refills, offsets at the address limit, malformed layouts,
quotas, header/frame limits, cancellation during refill and reader reuse.
All 96 encoded packets across the original MKV and four authored laced AAC
documents have independent size and SHA-256 references. Tests verify every
frame range and stored block timestamp in managed and Native AOT builds.

Metadata checks cover independent declarations and codec facts for all six timed
tracks in those five files, including exact codec-private offsets and hashes.
Shared tests cover defaults, ordering, duplicates, native timestamp units, UUIDs,
cropping, text/count quotas, constructor failures and cancellation during long
text and CRC reads. A virtual one-terabyte CodecPrivate extent without a parent
CRC is indexed with 4,108 media bytes and fewer than sixteen source reads.
Every truncated prefix of the minimum Info payload rejects and releases storage.

Packet-index checks verify every independent packet in physical order and reverse
per-track order, including all payload sizes/hashes and stored first-frame clocks.
Synthetic checks cover 1,500 interleaved blocks, all 256 frames in a block, late
Cluster timestamps, unknown Cluster lengths, shared and global byte limits,
incomplete-index access, malformed BlockGroups and cancellation during a pending
source read. Successful, failed and canceled reads preserve source ownership.

Clock tests compare 1,645 independently computed exact rational expressions,
including delay cancellation, half-nanosecond ties, binary64 scale boundaries and
256 AAC frame offsets at four sample rates. The five real files also verify
common first-frame PTS against independent per-stream FFprobe time bases.
After warmup, 4,096 unit-scale timestamp/duration pairs allocate zero managed
heap bytes on the measured thread in both managed and Native execution.

Public-reader checks cover native/common metadata, unknown codecs, recurring
headers, checksum policy, aggregate limits, unknown-Cluster traversal, cancellation
and concurrent-operation rejection. All 178 packets across six files pass through
the public decode path, covering 137,344 mono audio samples and eight YUV pictures.
Every video picture is selected again through indexed seeking in reverse order.
Movie-time MP4 and Segment-time MKV conversions select the corresponding picture;
complete WAV and PNG outputs match byte for byte on the common fixture.

The Native AOT CLI probes the MKV, exports complete 48 kHz AAC and 8 kHz MP3
audio to PCM16 WAVE, and renders the requested video preview. Independent readback
verifies 77,824 and 47,232 mono output samples, all PNG CRCs and sRGB/pixel-aspect
tags, and every decoded PNG component.

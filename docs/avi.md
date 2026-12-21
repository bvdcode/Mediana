# AVI

For declarations and isolated video seeks, [open a deferred index](hls-vod.md#deferred-input-indexes)
with `AviReader.OpenSeekIndexAsync`. The first window loads packet addresses from
`idx1` or OpenDML tables. Missing tracks and video or fixed-size tracks shorter
than their declared duration are rebuilt from movie chunk headers. AVC windows
inspect restart points and cache verified presentation slots. A codec requiring
a continuous clock can require indexing the full selected track.

`Mediana.Containers.Avi` reads known-length random-access RIFF/AVI sources and
OpenDML `AVIX` continuations. `AviReaderFactory` identifies content by its RIFF
signature; filenames do not select the reader. Register the factory with
`MediaEngineBuilder.AddContainer`.

For [OpenDML AVI](https://www.jmcgowan.com/odmlff2.pdf), the main header
(`avih`) can count only the first RIFF segment. The reader uses the full
`odml/dmlh` frame count and the first video track's rational clock. If a
multi-segment file omits that count or sets it to zero, the track length
from `strh` supplies the frame count.

The reader implements `IIndexedPacketTimingReader`,
`IIndexedPresentationTimingReader` and `IIndexedPacketRangeReader`.
Opening reads stream headers and indexes into allocator-backed packet tables. MJPEG, PCM, Microsoft MPEG-4 v3 and WMV2
payload is read only when a packet is requested. MPEG-4 Visual reads bounded picture-header prefixes
to build its presentation clock. Supported index representations are `idx1`
with movie-relative or file-relative addresses, OpenDML standard chunk indexes,
and super indexes. Each referenced packet's chunk identifier and length are
checked before publishing it. Indexless files require a scan of chunk headers;
encoded payload is skipped. Record lists and odd-byte padding are respected.
After the initial RIFF, file-level `JUNK` chunks are validated against the
source extent and skipped without reading the filler.
Compatible mode accepts a 48-byte `strh` ending at `dwSampleSize` and reports
the missing `rcFrame` through the warning handler. `MediaFile` uses this mode.
Strict mode requires the full 56-byte stream header. Both modes reject
truncated sample sizes and partial rectangles.
Compatible mode also accepts zero-filled bytes after the final top-level
chunk and reports their count. Strict mode requires a valid chunk structure.
For single-stream operations, AVI retains the original stream indices and
indexes only the selected stream. The other tracks expose their declarations
and opaque codec framing without a packet index.
[Original AVI corpus and selected-stream boundary checks](performance/results/2026-12-06-avi-layout/README.md)
These structures follow Microsoft's [AVI RIFF reference](https://learn.microsoft.com/en-us/windows/win32/directshow/avi-riff-file-reference),
[legacy index](https://learn.microsoft.com/en-us/previous-versions/windows/desktop/api/aviriff/ns-aviriff-avioldindex),
and [OpenDML indexes](https://learn.microsoft.com/en-us/previous-versions/windows/desktop/api/aviriff/ns-aviriff-avimetaindex).

Stream clocks retain reduced `dwScale/dwRate` rationals and `dwStart` offsets.
Empty video chunks advance time and extend the previous picture's presentation
interval without allocating a synthetic picture. Per-track indexed access does
not alter sequential cursors. Sequential packets retain source interleaving.
Timing and seek queries read no compressed payload.

`GetPacketSizeAsync` obtains the stored packet size without accessing the
source. `ReadPacketRangeAtAsync` accepts a byte offset within the logical
packet, including an MP3 frame split across chunks. It stops at the packet
end and preserves the sequential cursor. The reader verifies chunk headers
on access for entries that still require RIFF validation. H.264 opening
verifies them with the slice prefixes, so subsequent ranges read only
the requested bytes.

By default, the reader groups nearby H.264 chunk headers into reads of up to
4 KiB to reduce round trips. For sources billed by transferred bytes, use
`new AviReaderFactory(new AviReadOptions { CoalesceAvcHeaders = false })`.
This reads each chunk header and an initial slice prefix separately from
other chunks. The parser requests more bytes within the packet when needed.
Both modes validate the chunk identifier and length against the index.
For non-key chunks at least as large as the read-ahead window, the initial
probe uses cached bytes when available and avoids filling a whole window
on a miss.

`MJPG` maps to the shared complete-picture `mjpeg` decoder representation. PCM
uses the existing WAVE configuration and sample decoder. Other compression
identifiers retain native configuration and chunk framing for inspection and
explicit client handling; they do not claim decoder support. Presentation times
for unsupported reordered video remain unknown rather than copying decode time.
Declared MPEG-4 Part 2 FourCCs use the shared [MPEG-4 Visual decoder](mpeg4-visual.md).
An all-zero bitmap format extension leaves the codec configuration in band.
AVI chunk decode clocks remain distinct from exact reordered VOP presentation
clocks. Display duration can differ from a chunk's transport duration.
An `AviReaderFactory` configured with `AviReadOptions.ValidationMode` set to
`Compatible` uses the AVI stream clock for unpacked I/P tracks whose coded
VOP times are all identical. It reports the recovery through `WarningHandler`.
The CLI uses this policy. Streams with B-pictures or packed transport continue
to require valid VOP timing.

`MP43`, `DIV3` and `WMV2` map to separate [codec representations](mpeg4-visual.md#microsoft-mpeg-4-v3-and-wmv2)
with coded dimensions from `strf`. Their presentation clocks follow the AVI
index because these streams decode in display order.

`VP80` and `VP90` use the shared [VP8](vp8.md) and [VP9](vp9.md)
access-unit formats. Each variable-size video chunk carries one access unit.
Visible pictures use the AVI stream clock. [AVI FourCC mappings](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavformat/riff.c)
[VP8 and VP9 measurements](performance/results/2026-12-10-avi-vpx/README.md)

PAL and NTSC DV25 Type-2 `dvsd` tracks use the [DV decoder](dv.md). Every DV video
packet is independently accessible. OpenDML `vprp` describes display geometry
and supplies a sample aspect ratio when the relevant terms are present.

AVI `FFV1` tracks use `Ffv1DecoderFactory` from `Mediana.Codecs.Ffv1`.
The decoder supports 8-bit planar 4:2:0, 4:2:2, 4:4:4 and 4:1:1 with
Golomb–Rice and range entropy coding. Versions 0 and 1 carry parameters in
the opening picture. Version 3 uses its external configuration and verifies
slice CRCs when present. Seeking restarts at an indexed FFV1 keyframe and
rebuilds entropy contexts through the requested picture. See [RFC 9043](https://www.rfc-editor.org/rfc/rfc9043.html).

`MediaFile.ProbeAsync` reports dimensions, pixel format, sample depth and
chroma sampling in `MediaInfo.StreamMetadata` for HuffYUV, FFVHUFF, Ut Video
and Lagarith. Lagarith uses the first byte of the opening packet to identify
its picture layout. The other three formats supply it in the stream headers.

`HFYU` and `hfyu` tracks use [`HuffYuvDecoderFactory`](huffyuv.md).
Each variable-size video chunk carries an independently decodable picture.
The decoder uses the bitmap format block to select the predictor and Huffman
tables, and seeking uses the AVI packet index.

Classic eight-bit Ut Video tracks use [`UtVideoDecoderFactory`](ut-video.md).
Their picture bands and Huffman lengths are carried in each variable-size
chunk. All pictures use the declared AVI stream clock and are independently
seekable.

`LAGS` video chunks use [`LagarithDecoderFactory`](lagarith.md). Each
coded picture is independently accessible. Native GBR, alpha and YUV
output follow the picture declaration and the AVI track clock.
[Lagarith FATE inputs](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/tests/fate/lossless-video.mak)

DivX/Xvid packed bitstreams are normalized into one VOP per logical packet.
Opening structurally scans packed reference chunks with bounded scratch storage
to locate secondary VOPs. It retains only packet ranges and timing metadata,
without decoding or retaining the complete compressed movie. Only declared
transport placeholders with matching reference clocks and valid stuffing are
removed. This includes the full `0x7F` stuffing byte after alignment in DivX
placeholders. Uncoded pictures that advance presentation are rejected explicitly.
Every split packet retains the original physical chunk extent for validation
when read. Ordinary MPEG-4 AVI retains prefix-only clock indexing.

Complete-chunk indexes can carry a paired-field [AVI1 Motion JPEG picture](mjpeg.md).
Field-subdivided indexes and packets containing multiple complete pictures
remain outside the supported mapping.

The independent interleaved MJPEG/PCM corpus verifies every packet's bytes,
stream, offset, timestamp and duration against FFprobe. The complete public
processing operation decodes both streams and encodes AVC/AAC to MPEG-TS.
Structural tests cover both legacy origins, standard/super indexes, indexless
files, record lists, fractional clocks, delayed starts, repeated pictures, short
reads, truncation and allocation cleanup.

The packed Xvid corpus also checks full decoding, reverse seeking to every
picture, previews and whole/interval AVC encoding against independent output
from the original AVI. Structural tests cover split-chunk extent validation,
placeholder clocks, display durations, cancellation and released index storage.

## Motion JPEG output

Register `MjpegEncoderFactory` with `AddVideoEncoder` and `AviWriterFactory`
with `AddContainerWriter`. The writer accepts one progressive Motion JPEG
track on a seekable destination. Every packet contains an independent baseline
JPEG picture. It writes a movie-relative `idx1` and completes the classic RIFF
headers in `CompleteAsync`. The destination remains open.

The packets must have a constant positive duration and contiguous presentation
times. The stream header stores the exact frame interval as `dwScale/dwRate`.
The AVI timeline starts at zero and preserves all intervals relative to the
first packet. Classic RIFF sizes use 32-bit fields.

The encoder accepts straight sRGB RGBA32 and full-range 8-bit planar JFIF
components. `JpegEncoder.GetComponentColor` specifies the input color labels
for a chosen sampling. Planar storage must have the matching grayscale, 4:4:4,
4:2:2 or 4:2:0 layout. The encoder uses the source planes directly and writes
the sample aspect ratio in each picture's JFIF header.

## H.264 video

H.264 AVI tracks use the `h264` codec identifier. Complete Annex B access
units use `H264AnnexBDecoderFactory`. Length-prefixed access units use
`H264DecoderFactory`. Register both factories with the AVI reader to open
either representation through the same media engine.

Opening reads the AVC configuration and the first slice header of each indexed
video chunk to establish presentation order. The [AVI measurements](performance/results/2026-12-15-avi/README.md)
compare grouped and separate reads, packet throughput and frame selection.
One frame picture per chunk is supported. H.264 picture order
assigns the AVI display intervals to individual pictures. The reader moves DTS
earlier by the largest positive difference between a picture's decode and display
slots. Presentation timestamps and decode intervals are preserved. Full remuxing
interleaves the indexed tracks by DTS. Keyframe selection uses IDR pictures validated
against opening SPS/PPS and parameter sets carried by the restart packet.
For progressive AVC, the active sequence of the first slice supplies the
opening video format for HLS planning without decoding a picture.
The indexed source supports elapsed previews and on-demand HLS transcoding.
For a selected random access candidate, length prefixes let the inspector skip
slice bodies. Annex B requires scanning the candidate for all start codes.
The inspector uses bounded windows and reports an inconclusive result when
the headers cannot be verified.

The [AVC fixtures](../tests/Mediana.Containers.Avi.Tests/Data/h264-fixture.md)
cover B pictures in four closed GOPs. The first and middle HLS segments are
decoded individually and compared against the reference in presentation order.

## Audiovisual HLS

The shared HLS audio preparation opens AVI through its registered reader and
decodes PCM through the same audio registry used by other media operations.
The CLI can encode MJPEG/PCM input as H.264/AAC HLS with several video sizes:

```text
mediana hls encode input.avi output-directory --audio-stream 1 --audio-codec Aac --segment-ms 6000 --widths 1280 640
```

Stream indices are selected from `mediana probe input.avi`. The independent
1.5-second MJPEG/PCM fixture produces two variants with three aligned
half-second segments each. All 12 pictures and 72,000 input PCM samples are
processed, with 1,024 AAC priming samples and 704 padding samples. FFmpeg reads
the master and both media playlists without errors. Managed and Native AOT
checks compare every prepared PCM sample and timestamp and verify buffer release.


## G.711 and ADPCM audio

For G.711 A-law and μ-law, IMA ADPCM and Microsoft ADPCM, register
`WaveCompressedAudioCodec` for the desired encoding as both an audio decoder
and a metadata reader. The AVI stream must declare its sample size in complete
WAVE blocks and advance by one block per tick. The decoder starts independently
at each block. [Audio fixtures](../tests/Mediana.Tests/Data/ReadSupport/pcm-containers.md)
exercise seeking and full PCM comparisons.

## MP3 audio

WAVE format tag `0x0055` maps to complete Layer III frames. The reader normalizes
several frames in one chunk and frames spanning several chunks, including a
header split between chunks. It retains source chunk ranges and validates each
addressed chunk when reading a packet. Opening reads frame headers and builds
sample-exact timing without retaining compressed audio or decoding it.
Declared WAVE sample rate and channel count must match the frames. Coded timing
uses `1 / sample rate`, independently of the AVI byte or frame clock. Reservoir
back references determine the packet's restart indication; a container index
flag does not establish independent MP3 decoding.

Indexed MP3 seeks select the frame at the requested audio time and read only
the preceding packets needed to restore the bit reservoir and synthesis history.
The decoder emits PCM starting at the selected packet. Use a sample window for
an exact interval within that packet.

The independent MJPEG/MP3 fixture matches every FFprobe packet hash. Structural
tests cover chunk sizes from one byte to the complete audio stream. HLS exports
have been independently decoded both with MP3 stream copy and with AAC encoding.

## Segment requests

`AvcHlsTranscodeSession` also accepts an indexed AVI reader, its registered
video decoder and explicit output preparation. PCM audio can be supplied
through `HlsAacEncoding`. Planning and initialization do not read compressed
packets. The MJPEG/PCM test requests half-second audiovisual windows in order
2, 0, 1, 2; each request reads only local payload and required audio warm-up,
releases its work and reproduces identical bytes when repeated.

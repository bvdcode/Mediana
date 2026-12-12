# Ogg reading

`OggReaderFactory` registers Ogg Theora, Opus, Vorbis and FLAC in the container pipeline.
`OggReader.OpenAsync` supplies independent and sequential packet access, stream
configurations, native properties, UTF-8 comment tags and granule-based duration.
It borrows an immutable random-access source and preserves its sequential cursor.
Calls on a reader must not overlap. Encoded packet leases may outlive the reader.

Opening scans the complete file and verifies page checksums by default. It retains
codec headers and an allocator-backed packet index, without retaining compressed
media. A single verified page is cached for packet reads. Packet assembly handles
continuations across pages, interleaving and empty packets. Failures during indexed
reads preserve cursors and can be retried; failed opening releases its index.

Each logical stream has a separate zero-based stream index. Chained links can
reuse serial numbers and remain separately selectable. Their local timelines are
preserved; selecting one stream does not concatenate other links. The container
duration is exposed when there is exactly one logical stream. Individual stream
durations remain available for multiplexed and chained sources.

Opus retains its 48 kHz media clock, pre-skip, output gain, input sample-rate
declaration and channel mapping. Vorbis configuration uses Xiph lacing for its three
headers. Setup inspection reads codebook structure, floors, residues, mappings and
packet block modes without expanding spectral vector tables. Container indexing does not decode audio or video. Register `OpusDecoderFactory` or `VorbisDecoderFactory` for managed
PCM decoding; see [Opus decoding](opus-decoding.md) and
[Vorbis decoding](vorbis-decoding.md). Register `TheoraDecoderFactory` for managed planar video; see
[Theora decoding](theora.md). Unsupported logical-stream codecs fail explicitly.

FLAC mapping 1.0 preserves STREAMINFO and Vorbis comments for each logical link.
The index derives packet lengths in samples from the native FLAC frame headers
and locates them on the granule clock, including streams with a nonzero origin.
With `OggReadOptions.ValidationMode` set to `Compatible`, the reader also
accepts the historical unversioned FLAC mapping. The exact `fLaC` identification
packet precedes STREAMINFO, and the last metadata packet can share a page with
audio. The warning handler reports this mapping once per logical stream. Page,
packet, checksum and end-of-stream validation still apply.
Register `FlacDecoderFactory` for signed 32-bit PCM with the source precision
left-aligned and for indexed access to independently coded frames.

Theora retains the frame clock, crop, sampling, pixel aspect ratio, color-space
identifier, bitrate and quality hints. Revision-zero granules locate the beginning
of a frame and revision-one granules locate its end. Both expose the same packet
presentation intervals, including a representable nonzero origin.

`FindSeekPoint` searches the retained packet index without source reads and
returns a preceding Theora keyframe when the selected stream is video.
`GetPrerollStart` combines requested history with at least 80 ms for Opus and one
preceding packet for Vorbis, and the preceding keyframe for Theora. FLAC frames
need no history. Raw packet durations retain coded samples.
`GetPresentationDuration` accounts for Opus and Vorbis final granule trimming
and Vorbis's first overlap packet. `GetPacketTiming` exposes original indexed
clocks for every stream without payload reads. Opus pre-skip remains a separate
beginning-of-stream declaration.

`OggPacketReader` is the forward-only framing API for sequential sources. It
provides packets and page granules without interpreting codec syntax. Single-page
packets share immutable page storage; continued packets are assembled once on
completion. Page sequence, continuation, stream boundaries and CRC are checked
before their packets are published. A failed sequential read faults this reader.

The reference corpus checks every compressed packet and packet timestamp against
independent demuxing for stereo Opus and Vorbis. Additional tests cover maximum-size
pages, continuations, UTF-8 tags, repeated and reverse requests, chained links,
checksum failures, cancellation, preroll and allocation release.

Framing follows [RFC 3533](https://www.rfc-editor.org/rfc/rfc3533.html), Opus clocks
and headers follow [RFC 7845](https://www.rfc-editor.org/rfc/rfc7845.html), and Vorbis
setup and overlap follow the [Vorbis I specification](https://www.xiph.org/vorbis/doc/Vorbis_I_spec.html).
The FLAC mapping follows [RFC 9639 §10.1](https://www.rfc-editor.org/rfc/rfc9639.html#section-10.1).

## Writing FLAC

`FlacEncoderFactory` accepts interleaved signed16 or signed32 PCM in the default
FLAC channel order. An explicitly configured lower precision requires the
source samples to be left-aligned with zero padding. The encoder selects
constant, verbatim or fixed-prediction subframes, partitions Rice residuals
and chooses a stereo assignment per frame. It emits independent, checksummed
frames with up to 4,096 samples. The last frame carries its exact sample count.
Set `EnableLinearPrediction` on the encoder factory to evaluate a linear
predictor in addition to the fixed predictors.

Create `OggWriterFactory` with the encoder's stream declaration and use
`MediaOperations.EncodeAudioAsync` with a sample-exact PCM reader. The muxer
writes one FLAC logical stream with mapping 1.0 headers. It splits large
packets across pages and checks frame numbers, granules and the packet sample
clock. It retains one packet to mark the end-of-stream page and borrows a
writable destination. An explicit serial number makes the file reproducible.
The streaming encoder leaves the STREAMINFO total and MD5 unspecified. The
last Ogg granule records the exact number of samples.
[Independent PCM checks and performance](performance/results/2026-12-10-flac-ogg-encode/README.md)

Use [the native FLAC writer](audio-guide.md#writing-native-flac) to produce a
`.flac` file with the same encoder.

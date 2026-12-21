# Indexed HLS fragments

For MPEG-TS with track-by-track copy and encoding, see [indexed VOD planning](hls-vod.md).

`Mp4FragmentHlsSession` generates fMP4 HLS segments from a non-fragmented MP4/MOV
source. Opening reads the container index and required codec configuration, without
remuxing the preceding media. Segment planning uses container sync declarations;
each request inspects its opening AVC access unit before publishing a fragment.
The caller supplies an immutable random-access source, an allocation budget and
destinations. Calls on the same session must not overlap.

```csharp
await using Mp4FragmentHlsSession session = await Mp4FragmentHlsSession.OpenAsync(
    source, allocator, videoStreamIndex: 0, audioStreamIndex: 1,
    cancellationToken: cancellationToken);

string playlist = session.CreateVodPlaylist("init.mp4", number => $"{number}.m4s");
await session.WriteInitializationAsync(initializationDestination, cancellationToken);
await session.WriteSegmentAsync(requestedSegmentNumber, segmentDestination, cancellationToken);
```

The playlist uses HLS version 7 and `EXT-X-MAP`. An application serves the playlist,
initialization and requested fragments independently; creating the playlist does
not create media files. Segment numbers are zero-based. Requests can arrive in any
order and can be repeated. No prior transport-counter snapshots are required.
The session owns its reader, borrows the source and leaves destinations open.
Failed or cancelled output must be discarded; the same session can retry.

Initialization preserves selected sample descriptions, original media time bases,
display matrices, language declarations and edit lists. Sample tables and movie/
track durations are empty, with `mvex/trex` describing subsequent fragments. Each
fragment carries `tfdt`, movie-fragment-relative offsets, sample duration/size/flags
and composition offsets. Encoded sample bytes are copied unchanged. Only the
requested ranges and their opening AVC packet are read; opening inspection currently
reads that one packet separately before fragment writing.

The current session selects AVC video with optional AAC audio. Container sync
declarations must describe non-overlapping presentation windows; a falsely declared
IDR fails when requested. Audio retains its continuous coded timeline rather than
restarting an encoder per segment. The playlist does not declare independent audio
decoding. Source immutability, available random access and the existing MP4 timeline
and codec restrictions apply.

`Mp4FragmentWriter` is the container-layer API for initialization and arbitrary
contiguous sample ranges, separate from HLS boundary planning. It buffers fragment
metadata and one input packet, rather than a complete segment. Header storage counts
against the supplied allocator. It does not decode samples or establish random
access for arbitrary caller-selected ranges.

`Mp4HlsSession` supplies the MPEG-TS path with index-only opening. Each requested
segment validates its AVC IDR and reads only its selected packets. The final PES
of each populated PID is split with adaptation stuffing to finish the continuity
counter at fifteen; repeated PAT/PMT sections finish their counter cycles too.
The next independently generated segment starts at zero. PTS/DTS remain on the
source timeline, and the preceding indexed decode timestamp bridges PCR output.
This preserves continuous concatenation without a preceding payload scan or
playlist discontinuities (RFC 8216 section 3). The added overhead is bounded by
15 TS packets per populated elementary PID and 30 table packets per segment.
Audio decoder history is still required across ordinary AAC/MP3 boundaries;
this packetization does not advertise independent audio decoding.

The AVC/AAC regression source passes requests in reverse order and repeated final
requests. Managed tests verify cold-opening reads outside every media sample,
requested byte ranges, unchanged payloads and clocks, cancellation, failed reads,
allocator release and operation serialization. FFmpeg independently decodes the
generated fMP4 playlist to exactly the original video's YUV420 pixels and audio's
Float32 PCM bytes.

A Native AOT consumer also passes reverse and repeated segment requests. On a
30-minute AVC/AAC MP4 (17,929,339 bytes), opening reads 586,471 bytes of index and
configuration. Requesting segment 873 of 874 reads a further 19,444 bytes and writes
a 20,022-byte fragment. The allocator retains 586,415 bytes for the session and zero
after disposal. This checks cold I/O on a long timeline; it is not a throughput
comparison with other implementations.

## Encoding requested video windows

`AvcHlsTranscodeSession` encodes a requested video interval using an indexed reader
and a registered video decoder with restart inspection. Creating the session only
validates declarations and builds AVC configuration; it reads no source packets and
encodes no frames. A cold request seeks to the preceding verified restart point
and decodes the necessary preroll. Each request creates a fresh encoder for the
selected window. The first output picture is an inspected IDR.

Adjacent frame-aligned requests on the same session reuse video decoder state
and the first frame of the next window. For a forward jump, the reader
compares the next unread packet with the latest restart candidate before the
target. It continues decoding through the gap unless a codec-validated restart
can skip more packets. The encoder receives only the requested window.
Repeated and backward requests use the indexed restart path. A cold request
inside a long prediction chain still needs the reference pictures from its
preceding access point. Closing the session releases retained pictures.
Setting `AvcHlsTranscodeSession.ReuseVideoDecoder` to false releases them
immediately and selects independent decoding for subsequent requests. Parallel
indexed group encoding manages its own group decoders.

```csharp
HlsVideoWindow[] windows = indexedWindows
    .Select((window, number) => new HlsVideoWindow(number, window.Start, window.Duration))
    .ToArray();

await using AvcHlsTranscodeSession session = AvcHlsTranscodeSession.Create(
    reader, sourceStreamIndex, decoderFactory, decodedVideoFormat, windows, allocator,
    new H264EncoderOptions { Quantizer = 26 });

string playlist = session.CreateVodPlaylist("init.mp4", number => $"{number}.m4s");
await session.WriteInitializationAsync(initializationDestination, cancellationToken);
await session.WriteSegmentAsync(requestedSegmentNumber, segmentDestination, cancellationToken);
```

A caller with a spare CPU core can decode and prepare the following frame while
encoding the current frame. This holds up to one extra prepared frame. The default
call processes the stages sequentially.

```csharp
await session.WriteSegmentAsync(requestedSegmentNumber, segmentDestination,
    overlapVideoPreparation: true, cancellationToken: cancellationToken);
```

Windows are supplied from an index or application timeline. Their numbers must be
contiguous and zero-based, with positive durations and adjacent presentation
intervals. Both boundaries must coincide with source frames; an end inside a frame
fails before any bytes are published. A boundary can fall between source IDRs.
Window clocks need not equal the track clock. Frame timing must be exactly
representable in the output track's time base.

The encoding session uses `MediaEngine.OpenProcessingAsync`, with the same codec
selection, indexed seeking, frame preparation and packet merge as file operations.
`VideoPreparationOptions` applies orientation, explicit pixel precision and maximum
dimensions before encoding. The supplied input video format must match the decoder's
output, including color interpretation and sample aspect ratio. Output pixels are
already oriented and the output display matrix is identity.
The reader and allocator remain borrowed; operations on either the session or its
reader must not overlap. Requests can be repeated after cancellation or an output
failure. Failed output is discarded by the caller.

Set `AvcHlsSegmentOptions.ParallelVideoGroupLimit` to decode, prepare and
encode several closed input ranges at once, emitting their packets in order.
This applies to progressive MP4 `avc1` with closed GOP boundaries that align
with the output keyframe cadence, using fixed-quantizer Fast CABAC. All workers
share the segment's input memory and read limits. If a parallel frame capacity
is supplied, each worker needs enough slots for its encoder's lookahead and
reordering. A higher group limit can use more memory.

Optional [B-picture encoding](h264-encoding.md#bidirectional-prediction) keeps
the source presentation window and AAC timestamps. Each fragment writes AVC in
decode order. Initialization maps the stored video times back to the source
timeline with an edit, and the fragment verifies complete presentation coverage.

Decoded pixels are released as frames are consumed. Encoded packet leases are
retained only for the requested segment so the complete `moof` can precede `mdat`,
without copying packet payloads. Buffer allocations use the supplied allocator.
`Mp4VideoFragmentWriter` exposes new AVC/HEVC track initialization and timed-packet
fragments separately from HLS. Its `avc3`/`hev1` sample entries permit parameter sets
in samples; decoder configuration is also included in initialization. It requires
explicit PTS, DTS, positive durations, sync indications and contiguous decode times.

### Original AAC audio

Set `copyAudioStreamIndex` to include a selected AAC-LC track in the same fMP4
initialization and requested fragments. The reader must expose indexed packet clocks.
Use the reader's linear movie timeline when source edit lists describe codec delay
or track offsets. Session creation and initialization perform no media payload reads.

Audio access units belong to the video window containing their original presentation
start, so adjacent requests carry every packet once. Their duration may cross the
video boundary; timestamps and compressed payload are preserved. The first window
can include up to two preceding packets for initial AAC overlap recovery. An explicit
MP4 timestamp offset and initialization edit preserve any negative preroll times.
Subsequent requests need no prior request or encoded-segment state. This mode copies
AAC and does not restart an audio encoder. The audiovisual playlist omits the
independent-segments claim because audio decoder overlap can cross segment boundaries.

Managed tests verify every copied audio payload and clock against the original
MP4, reverse/repeated cold requests, bounded source reads and released storage.
Independent FFmpeg playback of a 12-segment playlist decodes all 60 scaled pictures;
its complete decoded audio is byte-identical to decoding the original AAC source.
Native AOT also exercises repeated audiovisual requests using this shared operation.

### Encoding AAC audio

Supply `audioEncoding` instead of `copyAudioStreamIndex` to decode and encode the
selected audio alongside each requested video window:

```csharp
HlsAacEncoding audio = new(
    audioStreamIndex, audioDecoderFactory, decodedAudioFormat, audioPresentation,
    new AacEncoderOptions { BitRate = 128000 }, channels: 2);

await using AvcHlsTranscodeSession session = AvcHlsTranscodeSession.Create(
    reader, videoStreamIndex, videoDecoderFactory, decodedVideoFormat,
    new MediaDuration(2, new TimeBase(1, 1)), allocator,
    preparation: new VideoPreparationOptions { MaximumWidth = 1280 },
    audioEncoding: audio);
```

The caller declares the decoder's PCM format and exact audible source bounds.
Container presentation edits still restrict decoded samples. Channel preparation
uses the same Float32 conversion and explicit mono/stereo downmix as file encoding.
The source decoder must support indexed restart or bounded container preroll.
Creation validates these capabilities without reading source packets.

By default, audio encoding requires continuous decoded PCM timestamps. Packet timestamps and
packet durations alone do not prove this: a packet can declare one sample of
time while its codec produces 1024 samples, causing the next decoded block to
overlap it. The shared PCM clock reports the input sample position and exact
expected/received timestamps. It does not implicitly discard, stretch or synthesize
samples to reconcile a different timeline.

Set `HlsAacEncoding.FillGapsWithSilence` to fill missing PCM before encoding.
This covers delays at the start, gaps within the track, and the interval after its
last sample. The padded presentation spans the video windows and uses the
declared sample rate and channel layout, with downmix only when requested.
The source presentation still controls which decoded samples are audible.
Read and decode failures, unknown timestamps and overlapping PCM remain errors.

AAC access units use one global 1024-sample grid. It starts at the declared source
origin by default and at the first video window with gap filling enabled.
Each video window owns packets whose presentation starts lie within it;
the source's initial priming packet belongs only to its opening window. Requests
decode at most four preceding encoder blocks and two following blocks, in addition
to the source decoder's own preroll. The fractional per-frame bitrate budget is
reconstructed arithmetically from the grid offset. No earlier interval is encoded
and no saved encoder checkpoint or preceding request is needed.

`AacEncodingInterval` and `AacIntervalEncoderFactory` expose this mechanism outside
HLS. Pass the plan's `Input` and `Output` as `AudioEncodingRequest.selection` and
`packetSelection`. The request and shared processing engine retain no AAC-specific
branch. Empty packet intervals need no audio encoding request.

Bounded transient analysis uses the previous and current PCM blocks. Independently
encoded windows match continuous encoding byte for byte for identical PCM, including
transient transitions, fractional clocks, mono/stereo, 8/22.05/44.1/48 kHz and a
partial final frame. Compressed sources with perceptual noise substitution can
synthesize a different valid noise phase after seeking. Those sources are checked
for repeated-request determinism, unchanged packet clocks, complete packet ownership
and decoded signal quality rather than identical continuous-encode payloads.

The initialization contains an explicit finite presentation endpoint and a priming
offset. Its movie and track header durations remain zero as required for HLS fMP4.
Raw AAC decoding still returns complete 1024-sample frames; the consumer applies
the declared presentation endpoint when excluding tail padding. FFmpeg raw PCM
export includes the same final 512 padded samples for both the generated 12-second
source and the encoded HLS output. Those samples are excluded from audible-range
quality measurements.

Independent FFmpeg decoding of all 12 reverse-generated audiovisual segments yields
60 pictures and 576,512 raw mono samples. Over the declared 576,000 audible samples,
SNR against FFmpeg decoding of the source is 70.13 dB; 2048-sample neighborhoods
around the eleven joins measure 74.05–77.00 dB. The playlist omits the independent
segments claim because AAC overlap can span adjacent segments.

The `hls` command in `Mediana.ProcessingBenchmarks` measures opening/index reads,
requested-interval reads, complete encoding/muxing, elapsed/CPU time, peak RSS and
managed allocations. On the generated 30-minute AVC/AAC source (17,929,339 bytes),
opening reads 586,471 bytes and requesting second 1799 reads another 11,255 bytes.
One cold-process observation, including runtime compilation, is 781 ms elapsed,
761 ms CPU, 50.5 MiB peak RSS and 3.07 MiB managed allocations. The reader retains
1 MiB of pooled index storage; disposal releases the complete allocator budget.
This is a cold-I/O/ownership check, not a codec throughput comparison.

A separate before/after check encodes ten continuous minutes from a generated
30-minute 96×80, 6 fps AVC/AAC source to 32×26 AVC and mono AAC. Three alternating
pinned-CPU trials include indexing, decoding, preparation, both encoders, MPEG-TS
writing and disposal. All six 16,836,152-byte outputs have the same SHA-256
`554858b1b754fa92036af6d459e40b2d3e9eb6a4b76892a56495061f7b5a6fc2`.
Before/after median CPU is 30.034/30.293 seconds, elapsed time 30.755/32.098 seconds,
peak RSS 54.69/55.12 MiB and total managed allocation 187.89/188.01 MiB.
Bounded analysis adds no material allocation growth; these observations show about
0.9% more complete-operation CPU, rather than a throughput improvement.

All 60 independently decoded output pictures from a 12-second AVC source match
reference YUV pixels. Managed checks also compare the encoded packets with sequential
source decoding, including mid-GOP windows, reverse and repeated requests, clocks,
allocator release, cancellation and write/flush failures. These same independent
picture checks run under Native AOT.

On a generated 30-minute AVC file (1,801,168 bytes), opening reads 90,907 bytes of
index and configuration. Requesting the final one-second window reads a further
1,842 bytes, including the preceding GOP's decoder preroll, and writes a 1,331-byte
fragment. The allocator retains 90,851 bytes for the open reader and zero after
disposal. No earlier interval is encoded.

Segment and initialization requirements follow
[RFC 8216 section 3.3](https://www.rfc-editor.org/rfc/rfc8216.html#section-3.3)
and the [ISO BMFF byte-stream format](https://www.w3.org/TR/mse-byte-stream-format-isobmff/).

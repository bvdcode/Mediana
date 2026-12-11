# HEVC video decoding

`Mediana.Codecs.Hevc` decodes progressive HEVC Main, Main 10 and supported
Range Extensions pictures from Annex B streams and length-prefixed access units
with `hvcC`. It uses the
same syntax, transforms, prediction and in-loop filters as HEIC reconstruction.
It requires no native codec or external multimedia library.

Register `HevcDecoderFactory` alongside the required container readers:

```csharp
MediaEngine engine = new MediaEngineBuilder()
    .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
    .AddContainer(new MatroskaReaderFactory())
    .AddContainer(new HevcElementaryReaderFactory())
    .AddVideoDecoder(new HevcDecoderFactory())
    .Build();

await using RandomAccessStreamByteSource source = new(File.OpenRead("input.mp4"));
await using VideoSession session = await engine.OpenVideoAsync(source);
await session.SeekAsync(new MediaTimestamp(10, new TimeBase(1, 1)));
using VideoFrame? frame = await session.ReadFrameAsync();
```

The namespaces are `Mediana`, `Mediana.Codecs.Hevc`, `Mediana.Containers.Mp4`,
`Mediana.Containers.Matroska`, `Mediana.Containers.MpegTs`, `Mediana.Core.Timing`, `Mediana.Core.Video` and
`Mediana.IO`. To select the first frame at or after a target time, use
`ReadFrameAtOrAfterAsync(target)` after seeking. A seek begins at a validated IRAP;
required reference pictures are reconstructed and leading RASL pictures are
suppressed according to H.265 random-access rules.

For a raw `.hevc` or `.h265` file, register `HevcElementaryReaderFactory` from
`Mediana.Containers.MpegTs` and read frames sequentially. Recognition finds a
complete opening base-layer SPS in the first 4,096 bytes. The reader supplies
forward-only bytes and the decoder assembles base-layer access units. Frames are returned in
display order with unknown timestamps and durations. [Annex B measurements](performance/results/2026-12-10-hevc-annexb/README.md)
· [FATE coverage and temporal layers](performance/results/2026-12-10-hevc-fate/README.md)
· [FATE sequence boundary coverage](performance/results/2026-12-10-hevc-sequence-boundaries/README.md)

`MediaValidationMode.Compatible` can read reserved extension data from
version 1 parameter sets in the original 4:2:0 profiles. The decoder reports
the interpretation through `HevcDecoderOptions.WarningHandler`.
[Version 1 verification](performance/results/2026-12-10-hevc-v1-extensions/README.md)

For multilayer streams the decoder returns the independently decodable base
view and reports additional coded layers through `HevcDecoderOptions.WarningHandler`.
Dependent views remain open.
[Annex B and MP4 base-view verification](performance/results/2026-12-10-hevc-base-layer/README.md)

The decoder supports I/P/B pictures, short/long-term reference selection across temporal layers,
spatial/temporal motion prediction, merge and asymmetric partitions, explicit
weights, fractional interpolation, transform residuals, PCM coding units,
deblocking, SAO, WPP, uniform/explicit tiles and independent or dependent
slice segments.
Output is in display order, with source packet PTS
and duration, conformance cropping, color labels and sample aspect ratio.
Before decoding a picture, output advances if the decoded picture buffer needs
space. At a sequence boundary the next IRAP determines the fate of pictures
still awaiting output. An end-of-bitstream marker drains pending output.
`HevcRandomAccessInspector` validates slice headers independently of container
key-frame flags.

Application-specific NAL units 48–63 leave HEVC reconstruction unchanged.
Dolby Vision Profile 8.4 sources can therefore decode as their HLG base layer.
QuickTime `mebx` tracks alongside the video retain their sample description and
native packets as indexed data streams.

Output preserves planar 4:2:0, 4:2:2 and 4:4:4 Y/Cb/Cr. A 4:4:4 sequence
with the RGB matrix uses G/B/R plane order. Component precisions from eight
through sixteen bits retain their native values. Monochrome sequences return
one luma plane described by `VideoPixelFormat.GetGray` at the signalled
precision. Samples above eight bits occupy the low bits of native-endian
unsigned 16-bit words. `GetRow` returns bytes.
Use `MemoryMarshal.Cast<byte, ushort>` to read these samples. Plane stride can
retain coded padding after cropping.

For YUV with different luma and chroma precisions, use
`PlanarVideoPixelFormat.GetPlaneBitDepth` and the corresponding
`Planes[index].BytesPerElement`. Each plane keeps its own byte or word
storage. The shared sRGB converter and YUV420 preparation handle both
precisions directly.

The supported Range Extensions tools include coding-unit chroma QP offsets,
cross-component residual prediction, transform skip rotation and contexts,
implicit and explicit RDPCM, persistent Rice adaptation, high-precision
weighted offsets, scaled SAO offsets, extended transform precision and the
intra-reference smoothing switch.
[Range Extensions coverage and measurements](performance/results/2026-12-10-hevc-depth/README.md)
The decoder also accepts High Throughput profile 5 with supported sample
precisions. For residual groups with coefficient escape data, it applies
the signalled CABAC bypass alignment before sign and remaining-level bits.
[High Throughput conformance and measurements](performance/results/2026-12-10-hevc-high-throughput/README.md)
Decoding above twelve bits uses wider interpolation storage. Inverse
transforms widen their accumulators when the coefficient bounds require it.
[Wide-precision conformance and measurements](performance/results/2026-12-10-hevc-wide/README.md)
Output/reference pictures share pixel storage; frame publication does not copy a
picture. Each frame owns an independent lease which survives decoder reset or
disposal. Applications must dispose frames individually.

`SrgbConverter` and `SrgbPreview` accept these native sample precisions for
SDR conversion without an intermediate eight-bit YUV buffer.
Monochrome conversion respects the declared luma range and transfer.
HDR transfer functions require a separate tone-mapping operation. The H.264
encoder accepts eight-bit YUV and requires an explicit precision conversion
for higher bit depths.

CLI preview and animation commands register both AVC and HEVC decoding:

```text
mediana -i input.mp4 preview.png
mediana video preview input.mkv preview.webp --time-ms 10000
mediana -i input.hevc preview.png
```

One decoder instance is sequential; calls must not overlap. Drain ready output
before retrying a packet that returned `OutputRequired`. `CompleteInput` flushes
reordered frames. Failure or cancellation requires reset or disposal. Reset restores
the original parameter sets and requires a new IRAP. Decoder options expose optional
pixel, configuration-byte and NAL-count limits; defaults impose no application-size
cap beyond structural representation. The supplied allocator budgets pixel and
motion storage. Pooled syntax/filter metadata and object overhead are additional.

Strict validation is the default for the library. `HevcDecoderOptions.ValidationMode`
can select `MediaValidationMode.Compatible` to read older single-layer streams
with an unspecified profile, a PCM minimum below the minimum coding block size,
or a transform skip limit above the maximum sequence transform size. The decoder
reports each recovery through `WarningHandler` when it uses the affected
parameters. `HevcStreamMetadataReader` also accepts a validation mode and a
warning callback. The CLI selects compatible validation for video and probe.

Verification compares every visible Y/Cb/Cr sample of 208 display-order pictures
against independent FFmpeg decoding. Nine synthetic sequences cover both precisions,
I/P/B prediction, open/closed GOP, crop/SAR, explicit weights, WPP, independent slices
and several transform/reference configurations. Repeated forward/reverse seeks,
end-of-input, cancellation/reset, backpressure, timestamps and retained frame ownership are
also checked. Independent HM-18.0 references cover 129,888 arithmetic bins, 1,280
fractional predictions, 2,592 weighted predictions and 768 complete motion blocks.
The [ITU Main 10 PCM comparison](performance/results/2026-12-10-hevc-itu-pcm/README.md)
also verifies the complete native YUV digest and per-frame timing.
The [dependent segment comparison](performance/results/2026-12-10-hevc-dependent/README.md)
checks segments inside a tile row and segments starting at tile and WPP boundaries.
The [motion interpolation comparison](performance/results/2026-12-10-hevc-interpolation/README.md)
measures CPU, elapsed time and peak RSS on five complete Main and Main 10 inputs.
The [sample storage comparison](performance/results/2026-12-10-hevc-short-interpolation/README.md)
adds Xiph Crowd Run at 1080p50 and measures the 16-bit intermediate workspace.
The [SAO comparison](performance/results/2026-12-10-hevc-sao/README.md) records
native picture checks for band and edge filtering and the effect on complete decoding.
Range Extensions container tests also compare all 24 native pictures of a
twelve-bit 4:4:4 MP4 against an independent FFmpeg decode.
The [monochrome comparison](performance/results/2026-12-10-hevc-monochrome/README.md)
also verifies cropped and reordered 10-bit MP4 pictures, two ITU digests and
300 pictures with presentation timing from Xiph Old Town Cross.

The `hevc-aac-mebx.mov` fixture combines a 64×64 Main10 `testsrc2` encode
at 4 fps with a 44.1 kHz AAC stereo sine wave. Three indexed `mebx` tracks
carry one boxed sample each. The first video packet contains an unspecified
NAL unit. The public visual API returns the FFmpeg reference frame after a
0.5-second seek, and the public audio API returns all 45 AAC frames.

Syntax and reconstruction follow [ITU-T H.265](https://www.itu.int/rec/T-REC-H.265).
Independent reference software is [HEVC HM](https://hevc.hhi.fraunhofer.de/).

A 30-second 640x360, 24 fps decode check exercises 720 complete frames per pass.
Reusing the current-picture motion field reduces total managed allocations from
about 460 MiB to 262 MiB per pass (43%). The allocator's observed live peak grows
from about 2.13 MiB to 2.40 MiB because that field remains available for reuse.
Retained temporal references keep independent compact fields. Alternating old/new
process runs show no material CPU change from this storage change; whole HEVC
decoding remains slower than FFmpeg's single-thread decoder. These figures describe
this sequence and include owned output buffers; they are not a general throughput
claim or a zero-allocation claim for public frame publication.

Tile syntax follows H.265 sections 6.5.1, 7.4.7, 8.6 and 9.3. Coding order uses
tile-scan addresses; container timing and output remain in picture display order.
Each tile starts with initialized CABAC contexts and QP prediction. WPP rows
within a tile synchronize from that tile's second CTU. Prediction and SAO merges
cannot cross tiles; deblocking and SAO filtering respect both tile and slice
filter flags. Entry-point offsets include encoded emulation-prevention bytes.
The same tile geometry and entropy handling serve HEIF still-image decoding.

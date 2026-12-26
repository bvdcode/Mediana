# Whole-operation media comparisons

This Linux runner compares complete files in fresh processes, alternates execution
order, records elapsed time, process CPU time and peak RSS, and validates every
decoded sample outside the measured interval. See the
[workload registry and measurements](../../docs/performance/README.md).

The runner uses Python 3.12+, NumPy and Pillow for separate validation, `taskset`,
FFmpeg, and optional libheif **1.23.2** development headers/library. GNU time is
used when available for a separate child RSS high-water mark. The bundled
Python probe measures the child directly when GNU time is unavailable. None of these
reference tools are dependencies of the Mediana packages or CLI.

## Build

Build both managed executables from the same recorded product revision. The HEIF
consumer decodes the primary image into source-color RGBA8; it does not invoke
PNG encoding or an ICC transform. Both HEIF consumers include loading, decoding,
orientation, alpha, writing all visible pixels and process termination.

```sh
dotnet publish tools/Mediana.Cli -c Release -r linux-x64 -p:PublishAot=true -o artifacts/comparison/cli
dotnet publish benchmarks/Mediana.MediaComparison/HeifDecode -c Release -r linux-x64 -o artifacts/comparison/heif
pkg-config --atleast-version=1.23.2 libheif
cc -std=c11 -O2 -Wall -Wextra -Werror benchmarks/Mediana.MediaComparison/heif_reference.c \
  $(pkg-config --cflags --libs libheif) -o artifacts/comparison/heif-reference
```

The native reference explicitly selects libde265, strict decoding, two tile and
codec threads and source color-profile passthrough. `workloads.json` selects
nearest-neighbor chroma in both callers. Their current default is bilinear;
Mediana additionally exposes bicubic and Lanczos3. Different RGB values
are recorded by maximum error and RMSE, never silently accepted as byte-identical.
API definitions are in the
[libheif 1.23.2 source](https://github.com/strukturag/libheif/tree/v1.23.2/libheif/api/libheif).

## Run

Install validation dependencies with
`python3 -m pip install -r benchmarks/Mediana.MediaComparison/requirements.txt`.
The runner checks that its validation process starts before timing either engine.
Supply an alternate GNU time executable through `--variable resource_timer=<executable>`
when the default command is unavailable. Without GNU time, the runner starts the
bundled resource probe, which records the target child's `wait4` CPU usage and
`/proc` resident high-water mark.

Use the filenames and input hashes in the measurement report. `--case` is
repeatable. Select two available logical CPUs on different physical cores. The
scratch directory must have space for the largest decoded pair, approximately
1.6 GB for the current HEIC case. A pair is validated and deleted before the next
case; repetitions do not accumulate decoded files. The 30-minute 10 Mbit/s
transcode needs about 5 GB for its encoded pair, in addition to the inputs.
Logs and JSON remain in a new
output directory. Use the same output filesystem for both engines and report its
type. Do not use a memory filesystem when measuring storage throughput.

```sh
python3 benchmarks/Mediana.MediaComparison/run_comparison.py \
  --manifest benchmarks/Mediana.MediaComparison/workloads.json \
  --inputs <input-root> --scratch <scratch-root> \
  --mediana artifacts/comparison/cli/Mediana.Cli \
  --variable mediana_heif=<absolute-heif-consumer> \
  --variable heif_reference=<absolute-native-reference> \
  --variable heif_libraries=<libheif-library-directory> \
  --revision <product-commit> --cpus 2,4 --repeats 3 \
  --output artifacts/comparison/run
python3 -m unittest discover -s benchmarks/Mediana.MediaComparison -p 'test_*.py'
```

`metadata.json` preserves input and CLI hashes, the command templates, affinity,
revision and repetition count. `measurements.jsonl` preserves each process result,
including failures/timeouts. `validation.jsonl` records decoded sample counts,
maximum absolute error and RMSE. File hashes include headers; PCM validation
excludes WAVE metadata. Numerical validation runs in a separate process, keeping
its imports and buffers out of subsequent measured children. Every repeat hashes
the complete output. A byte-identical pair reuses its first full sample comparison
within the same case and immutable input; changed output requires a new comparison.
The validation record identifies the source repetition and method.
Transport validation checks every video packet for strictly increasing DTS and
reports the maximum PTS deviation from the source after normalizing the start.

CPU is Linux `wait4` user + system time for the specific measured child. Peak RSS
comes from GNU time's child resident high-water mark when GNU time is installed,
otherwise from the bundled probe's `/proc` resident high-water mark with a
`wait4` fallback, converted from KiB to bytes. It does not sum simultaneous descendants.
Capturing RSS from the native launcher excludes Python memory inherited before
the first executable starts. A regression check retains 64 MiB in the parent
and requires the small child's reported peak to remain below half that amount.
It includes runtime/native memory and is not a managed-allocation counter or peak
system RAM. These counters follow the
[Linux resource-usage contract](https://man7.org/linux/man-pages/man2/getrusage.2.html)
and [GNU time](https://www.gnu.org/software/time/).
Elapsed time includes startup, I/O and cleanup. File hashing and validation happen
after timing. A CPU allowance does not establish equal internal parallelism.

The tools are invoked directly. An alternative using detached workers, or a case
requiring aggregate process-tree memory, needs additional accounting. Invalid outputs retain their measurements;
successful process exit alone does not establish conformance or visual equality.

## Additional operations

The HEIF comparison executable also reads AVIF primary images through the
public image decoder. `avif_reference.c` uses libavif with dav1d and writes the
same source-color RGBA8 row format. Select `nearest` or `bilinear` in both
executables. The reference's optional `scalar-color` selects libavif's own
color conversion while keeping the same AV1 decoder.

```sh
cc -std=c11 -O2 -Wall -Wextra -Werror benchmarks/Mediana.MediaComparison/avif_reference.c \
  $(pkg-config --cflags --libs libavif) -o artifacts/comparison/avif-reference
```

`Operations` is a Native AOT consumer of public video, Ogg, spreadsheet and
animation APIs. It drains complete streams and releases owned frames. Video
output contains SHA-256 of every visible YUV plane, with its presentation clock;
this measures **decoding plus hashing**, rather than decoder work alone. The
video process log includes `live-buffer-bytes-at-output-max`, the highest
allocator total sampled immediately after receiving a frame. Peak RSS captures
the whole process, including memory used between frames. WebP and
TGS output contains every composited straight RGBA frame. Spreadsheet output
contains every numeric value as little-endian binary64, including stored formula
results; both readers buffer a row before asynchronous output.

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations -c Release -r linux-x64 -o artifacts/comparison/operations
dotnet build benchmarks/Mediana.MediaComparison/SpreadsheetReference -c Release
cc -std=c11 -O2 -Wall -Wextra -Werror benchmarks/Mediana.MediaComparison/webp_animation_reference.c \
  $(pkg-config --cflags --libs libwebpdemux) -o artifacts/comparison/webp-animation-reference
cc -std=c11 -O2 -Wall -Wextra -Werror benchmarks/Mediana.MediaComparison/tgs_reference.c \
  $(pkg-config --cflags --libs rlottie) -lz -o artifacts/comparison/tgs-reference
```

`SpreadsheetReference` uses ExcelDataReader 3.9.0 under .NET 10 JIT. The C
references use libwebp's complete-canvas animation decoder and rlottie's
synchronous renderer. The latter converts premultiplied ARGB to straight RGBA
before writing. Reference packages are confined to the comparison projects.

`workloads-images.json`, `workloads-extra.json`, `workloads-video.json` and
`workloads-copy.json` contain explicit commands for additional series. Supply
their executable variables through `--variable`. `Command.output` identifies the
actual product filename; the runner keeps it in place so relative HLS segment
references remain valid. HLS byte counts and fingerprints include every segment,
and a finalized VOD playlist is required. Use `soffice.bin` directly, with a fresh
`UserInstallation` profile per invocation, for LibreOffice comparisons.

Image validation converts declared ICC profiles to sRGB outside timing. Encoding
comparisons also measure decoded error against the common source image.
Transport validation decodes every picture against the original by frame order,
checks access-unit counts and records source PSNR in dB and SSIM. Copied AAC is
fingerprinted with canonical ADTS headers. Timestamp equality requires a
separate packet comparison.

Input preparation is separate from timing. Install `requirements-inputs.txt` for
the authored Office fixtures. `prepare_images.py` creates photograph variants,
a dense MMR page and a vector scene; `prepare_documents.py` creates fixed-geometry
DOCX/PPTX and a 400,000-cell XLSX with 80,000 cached formulas.
`prepare_webp_animation.py` encodes complete reference RGBA frames. Input geometry,
reference versions, preparation options and hashes belong in each result report.
## Video decode through EOF

The count-only operation reads the first video track, releases each decoded
frame and reports frame count, CPU, elapsed time, peak RSS and retained
allocator bytes. The separate pooled operation records per-frame SHA-256
for pixel validation. See the
[decode-only measurements](../../docs/performance/results/2026-12-01-sustained-avc/README.md#decode-to-end-of-stream).

```sh
Mediana.OperationComparison video-decode-count input.mp4
Mediana.OperationComparison video-decode-count input.avi 33
Mediana.OperationComparison video-decode-count input.avi 33 frames.sha256
Mediana.OperationComparison video-pooled input.mp4 output.sha256
```

## External video corpus

The FATE regression manifest pins 13 tracks by input SHA-256. It covers AVC in
MP4, QuickTime and Matroska, including High 10, 4:4:4, signed composition offsets,
fragmented MP4 and a 5,401-frame sequence. It also covers HEVC and AV1 in MP4,
ProRes in QuickTime, Theora in Ogg and VP8 and VP9 in WebM. The VP9 input
checks segmentation maps retained across pictures with different block sizes.
Obtain the files from the [FFmpeg FATE suite](https://fate-suite.ffmpeg.org/).
Keep the original directory structure in the input root and create the scratch directory.

```sh
python3 benchmarks/Mediana.MediaComparison/run_comparison.py \
  --manifest benchmarks/Mediana.MediaComparison/workloads-fate.json \
  --inputs <fate-root> --scratch <scratch-root> \
  --mediana <absolute-operation-consumer> \
  --variable mediana_operations=<absolute-operation-consumer> \
  --revision <product-commit> --cpus 2,4 --repeats 1 \
  --require-identical-frames --output <new-report-directory>
```

To prepare additional tracks, pass one or more globs relative to any local
corpus root. The probe report records each detected codec, profile, pixel
format and stream index. Add `--pin-inputs` when fixing the selected inputs
for regression tests.

```sh
python3 benchmarks/Mediana.MediaComparison/prepare_video_corpus.py \
  --inputs <fate-root> --glob 'mov/*.mp4' --glob 'mkv/*.webm' \
  --source https://fate-suite.ffmpeg.org/ --pin-inputs --output <new-manifest.json>
```

The corpus operation uses the Mediana container and decoder APIs. The
FFmpeg reference uses the probed native pixel format and disables automatic
scaling when source dimensions change. Strict framehash validation
compares every visible frame, presentation timestamp and duration. Unsupported
framing, decode errors and differing output appear in the per-case report.
Missing timestamps and durations are counted separately and prevent strict
agreement. Rational clocks are compared with a one-microsecond tolerance to
absorb integer timestamp quantization between framehash writers. For Annex B
elementary video, the corpus operation compares
native samples in display order with packet timing left unknown.
Bitstreams in conformance archives require extraction before probing.

The framehash writer uses an exact common clock for each presentation timestamp
and duration. A `#tb 0:` record applies to frames up to the next clock record.
Use `Mediana.OperationComparison video-corpus-yuv input output.yuv stream-index`
to compare native sample values outside the timed framehash runs.
Use `video-corpus-yuv-md5` with the same arguments to write one digest of
the visible samples in display order. The digest covers the same bytes as
native YUV output and retains no decoded video on disk.
For scalable AV1, append the operating-point index and `true` to emit every
shown spatial layer, or `false` to emit the last shown layer of each unit.

### Argon AV1 regression

The [AOMedia Argon 2.1.1 archive](https://aomedia.org/av1-video-decoder-verification-tool/)
contains `profile0_core/streams/test60.obu`, a Main 10 segment-quantization
and super-resolution case. Extract the Annex B stream into a local corpus
directory and remux it with FFmpeg 6.1.1.

Run `run_argon.py` for native sample validation directly from the archive.
Supply the archive, Mediana and `aomdec` paths, revision, output JSONL and
a scratch directory. Repeat `--group` for each archive group. The runner
compares packaged digests and calls `aomdec` on unresolved inputs. Use
`--reference all` to cross-check every input. Reuse the output path to
resume with the same selected inputs and executable fingerprints.

```sh
unzip -p argon_coveragetool_av1_base_and_extended_profiles_v2.1.1.zip \
  argon_coveragetool_av1_base_and_extended_profiles_v2.1/profile0_core/streams/test60.obu > test60.obu
ffmpeg -nostdin -v error -xerror -threads 1 -f av1 -framerate 24 -i test60.obu \
  -map 0:v:0 -an -c:v copy test60.mp4
ffmpeg -nostdin -v error -threads 1 -c:v libaom-av1 -i test60.mp4 \
  -map 0:v:0 -pix_fmt yuv420p10le -c:v rawvideo -threads 1 -f md5 -
```

The raw OBU SHA-256 is
`b82caff3a65307a83d9ec08967fb11a71da2e913faa4cd44c1bf1f269dd77886`.
The decoded YUV MD5 is `d6a5ef4edcf9835f73d52252bf25d5f7`, matching the
digest in the archive. Use [workloads-argon.json](workloads-argon.json) in the
corpus command above to compare the pinned MP4 against libaom with exact native
frame and timestamp verification.

### Argon AV1 tile-list reference

The [AV1 large-scale tile process](https://aomediacodec.github.io/av1-spec/#large-scale-tile-decoding-process)
uses a camera-frame header and externally supplied anchor frames. The Argon
2.1.1 tile-list groups provide the anchor count and tile-list count in the
reference recipe for each input. Build the AOMedia `lightfield_tile_list_decoder`
example from libaom 3.8.2 and run the check on Linux.

```sh
python3 benchmarks/Mediana.MediaComparison/run_argon_tile_lists.py \
  --archive argon_coveragetool_av1_base_and_extended_profiles_v2.1.1.zip \
  --reference aom-build/examples/lightfield_tile_list_decoder \
  --output tile-reference.jsonl --scratch scratch --timeout 240
```

Use the same runner with `--mediana path/to/Mediana.OperationComparison`
in place of `--reference` and a separate output file to verify Mediana.
The runner reads the recipe parameters and checks the packaged YUV1D MD5.
`--per-group 1` selects the smallest input from each of the six groups.
Reuse the same arguments and output file to resume. The checkpoint records
the selection and decoder fingerprints. The operation consumer can also
write YUV1D through `video-corpus-av1-tiles-yuv1d input.obu output.yuv anchor-count`.

## AV1 encoder comparison

```sh
Mediana.OperationComparison av1-lossless-encode input.y4m output.obu 120
Mediana.OperationComparison av1-encode input.y4m output.mp4 120 112 60
```

Both operations read the requested number of progressive 8-bit 4:2:0 frames
through the same YUV4MPEG2 input as the H.264 comparison. The lossless command
writes low-overhead AV1 temporal units. The MP4 command uses the supplied
quantizer index and writes an indexed MP4 through the library container
writer. The optional final argument sets the key-picture interval in frames.
Omit it to encode every picture independently. Compare compressed payload and file bytes, CPU, elapsed time and
peak RSS. For quantized output, validate native decoded samples against an
independent decoder and measure PSNR and SSIM against the source.

## H.264 encoder comparison input

The operation consumer accepts progressive, even-sized 8-bit YUV420 YUV4MPEG2 input
through the public encoder and MPEG-TS writer APIs:

```sh
Mediana.OperationComparison h264-encode input.y4m output.ts 26 0 48
Mediana.OperationComparison h264-encode input.y4m output.ts 26 4000000 60 cabac rd filter pooled
Mediana.OperationComparison h264-encode input.y4m output.ts 26 0 60 cabac fast filter pooled adaptive-b
```

Arguments select QP, target bits per second (zero selects fixed QP), and the IDR
interval in frames. Optional arguments select `cavlc`/`cabac`, `fast`/`rd`,
`unfiltered`/`filter`, `unpooled`/`pooled` and `ip`/`adaptive-b`, in that order.
Defaults are CAVLC, Fast analysis, disabled deblocking, unpooled media buffers
and I/P pictures. RD requires CABAC. `adaptive-b` measures High Profile with
fixed-quantizer Fast CABAC, temporal quantization and adaptive B-picture
transforms, matching the options of the corresponding transcode mode.
Pooling uses the existing caller-owned `MemoryPool<byte>.Shared` allocation path;
it changes buffer reuse rather than encoded pixels. Both buffer configurations
must be reported explicitly when comparing allocation totals and peak RSS.
Input uses an explicit frame rate, square or declared sample
aspect ratio, and center or left chroma location. The comparison assigns limited
range BT.709 color interpretation to these samples; prepare inputs accordingly.
The consumer rejects unsupported or truncated headers and frame tags, reads to
EOF, checks encoder completion and reports CPU, elapsed time, process peak RSS,
managed allocation totals and encoded packet bytes. It checks that all owned
media storage has been released. This separates encoding from source decoding;
whole-operation transcode measurements remain a separate workload.

The complete video-only MP4 comparisons write MPEG-TS with two-second IDR
intervals. Baseline/CAVLC uses buffered preparation, a target bitrate in bits
per second and a two-second rate-control buffer. The optional `slices` mode
allows two independent row slices per Baseline picture. Fast CABAC uses deblocking
and temporal quantization with a fixed base QP. Its `groups` mode takes the
maximum number of queued and encoder-held input frames. Append
`--integer-motion-search` to measure Fast CABAC using full-pixel luma
motion displacements. Append `--b-pictures` to allow a single non-reference
B picture between eligible anchors. The options can be used together. With
`--b-pictures`, `--adaptive-b-transform` uses High Profile with adaptive B-picture luma transforms.
Use `--b-qp-offset` with `--b-pictures` to vary the B-picture quantizer
independently for calibrated size and quality comparisons. The offset defaults to 4.

```sh
Mediana.OperationComparison h264-baseline-transcode input.mp4 output.ts 10000000
Mediana.OperationComparison h264-baseline-transcode input.mp4 output.ts 10000000 slices
Mediana.OperationComparison h264-fast-cabac-transcode input.mp4 output.ts 26 buffered
Mediana.OperationComparison h264-fast-cabac-transcode input.mp4 output.ts 26 groups 40
Mediana.OperationComparison h264-fast-cabac-transcode input.mp4 output.ts 26 groups 40 --integer-motion-search
Mediana.OperationComparison h264-fast-cabac-transcode input.mp4 output.ts 25 groups 40 --b-pictures
Mediana.OperationComparison h264-fast-cabac-transcode input.mp4 output.ts 25 groups 40 --b-pictures --integer-motion-search
Mediana.OperationComparison h264-fast-cabac-transcode input.mp4 output.ts 25 groups 40 --b-pictures --adaptive-b-transform
Mediana.OperationComparison h264-fast-cabac-transcode input.mp4 output.ts 25 groups 40 --b-pictures --b-qp-offset 5
```

The operation client also measures complete ALAC/M4A and DTS Core/MKV audio:

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj -c Release -r linux-x64 -o artifacts/operations
artifacts/operations/Mediana.OperationComparison audio input.m4a output.sha256
artifacts/operations/Mediana.OperationComparison audio input.mkv output.sha256
```

It decodes to EOF with pooled media storage, hashes native-endian interleaved PCM,
and reports samples, elapsed time, CPU, total managed allocations, process peak RSS
and retained allocator bytes. Compare complete fresh processes, with identical
sample representation and explicit reference threading. ALAC output is signed32;
DTS Core output is float32 in coded speaker order. Hashes across different lossy
reconstructions require a separate numerical PCM comparison.

For lossless packed audio, a paired workload can use the `.audiohash` output
extension. The operation client provides the native PCM digest and sample count.
FFmpeg provides the digest with `-f hash -hash sha256` after decoding to the
same PCM format. The validator checks the full digest for equality.

The `audio-corpus input output.f32le stream-index` operation exports native
interleaved Float32 samples in little-endian order. For these workloads, match
sample rate and channel order, and decode the complete stream with an independent
floating-point path. FFmpeg's libopus wrapper needs `-request_sample_fmt flt`
before the input. FFmpeg 6.1.1's native Vorbis decoder exposes floating-point
output. The corresponding libvorbis wrapper emits signed 16-bit samples.
Validation checks equal sample counts, finite data and the signal error on the
original sample grid.

The corpus consumer also opens raw AC-3 and E-AC-3 with line-mode dynamic range
compression disabled. Match the FFmpeg setting with `-drc_scale 0`. For streams
with different speaker ordering, set a workload's `reference_pcm_order` to the
zero-based reference channel indices in Mediana order. The validator applies
the permutation after timing and checks that both outputs contain complete
interleaved frames.

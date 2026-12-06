# Representative performance comparisons

The [format catalog](../formats/README.md) tracks variants and implementation.
This register tracks useful operations: an ordinary file and a difficult or long
file where they exercise different costs. It deliberately avoids a benchmark for
every extension, profile and parameter combination.

The implementation column comes from the format catalog for the listed
operation. Partial coverage can have a verified result for a specific input.
Planned operations and pending comparisons have empty timing cells. Decode
and encode use separate rows even when they share the same format family.

Each row names the comparison implementation. The two result columns report **CPU
time / elapsed time / peak RSS** for the same workload. CPU time is user plus
system time. Peak RSS is maximum resident process memory in decimal MB.
The linked reports identify the versions, source revisions, options and output checks.

Elapsed Δ and CPU Δ are `100 × (Mediana − reference) / reference`, calculated
from the unrounded measurements. Negative values mean lower elapsed time or CPU
use. Positive values mean higher elapsed time or CPU use. The raw medians in
[results.csv](results.csv) can be used to aggregate either metric.

The [December whole-file comparison](results/2026-12-01-refresh/README.md)
repeats 32 workloads with Mediana `9e51f1fb`. The two
[short December H.264 runs](results/2026-12-01-h264/README.md) use `47003aa3`.
The [cold HLS runs](results/2026-12-01-hls/README.md) use `7f447bdb` and
include a separate 1080×1920 result from two retained pairs. These reports
use an Intel Core i5-12450H with Ubuntu 24.04 x64 and .NET 11. Use the report,
revision and CPU affinity to group rows when calculating an average.

- [Workload categories](#workloads)
- [Additional benchmark reports](#additional-benchmark-reports)
- [Measurement contract](#measurement-contract)

## Workloads

- [Video decoding](video.md)
- [Video encoding and transcoding](video-encoding.md)
- [Audio codecs and processing](audio.md)
- [Images and animation](images.md)
- [Containers and packet framing](containers.md)
- [Streaming, ordinary workloads](streaming.md)
- [Streaming, heavy workloads](streaming-heavy.md)
- [Documents and graphics](rendering.md)

## Additional benchmark reports

| Workload | Compared with | Results |
| --- | --- | --- |
| Complete MKV to faststart MP4 with adaptive H.264 and AAC | Mediana 0.1.75 and FFmpeg/libx264 `veryfast` at matched PSNR | [Elapsed time, CPU, peak RSS, file size and decoded quality](results/2026-12-04-mp4-adaptive/README.md) |
| Repeated six-second MKV to MPEG-TS transcodes | Reopening the input versus using one indexed session | [Source bytes, seeks, CPU and elapsed time](results/2026-12-05-matroska-indexed-intervals/README.md) |
| 5472×3648 H.264 AVI decode and sequential 720p MPEG-TS output | Mediana before and after decoder changes, plus FFmpeg 6.1.1 for decoding | [Elapsed time, CPU, peak RSS, decoded hashes and segment clocks](results/2026-12-05-avi-6k/README.md) |
| 5472×3648 H.264 AVI decode under three seconds and sequential 720p MPEG-TS output | Previously optimized Mediana and FFmpeg 6.1.1 for decoding | [CAVLC and SIMD timing, peak RSS and output checks](results/2026-12-05-avi-3s/README.md) |
| H.264 CAVLC coefficient run placement in AVI | Mediana before and after grouped run placement, plus FFmpeg 6.1.1 | [Decode timing, CPU, peak RSS and MPEG-TS checks](results/2026-12-05-h264-cavlc-runs/README.md) |
| H.264 CAVLC coefficient parsing and inverse reconstruction | Mediana before and after direct coefficient reads, plus FFmpeg 6.1.1 | [Decode time by resolution, CPU, peak RSS and MPEG-TS checks](results/2026-12-05-h264-coefficient-windows/README.md) |
| H.264 CABAC decode, 180 seconds and 4,323 YUV frames | FFmpeg 6.1.1 | [CPU, elapsed time, peak RSS and frame hashes](../h264-cabac-performance.md#sustained-external-decoder-comparison) |
| H.264 CABAC encode, 720p and 1080p across 12 clips | FFmpeg 6.1.1 with libx264 `veryfast`, at matched video payload size | [CPU, elapsed time, peak RSS, output size, PSNR and SSIM](results/2026-12-01-h264-matrix/README.md) |
| H.264 Fast/CABAC encode at measured PSNR points | FFmpeg 6.1.1 with libx264 Main/CABAC and default `veryfast` | [CPU, elapsed time, peak RSS, output size and PSNR](results/2026-12-01-cabac/README.md) |
| Complete VP8, VP9, Theora and MPEG-4 Visual decode | FFmpeg 6.1.1 single-thread software decode | [CPU, elapsed time, peak RSS and output checks for 12 inputs](results/2026-12-01-video-codecs/README.md) |
| HEVC motion-field storage and AV1 reconstruction kernels | Mediana builds before and after codec changes | [HEVC decode allocations](../hevc-decoding.md) · [AV1 kernel timings](../av1-sample-precision.md) |
| On-demand HLS and MJPEG decode | Mediana builds and buffer configurations | [HLS interval requests](../hls-on-demand.md#encoding-aac-audio) · [MJPEG decoding and pooling](../mjpeg.md#complete-decode-performance) |
| MP3 encoding, two 30-second stereo inputs at 192 kbit/s | FFmpeg 6.1.1 with libmp3lame | [CPU, elapsed time, peak RSS, size and SNR](results/2026-12-01-mp3/README.md) |
| AAC-LC encoding on ten audio inputs | 3GPP TS 26.410 reference AAC core | [Actual bitrate and decoded SNR](../aac-reference-comparison.md#numeric-results) |
| Drawing, 111 text, table and vector workloads | ImageSharp 4.1.3, ImageSharp.Drawing 3.1.3 and Fonts 3.2.0 | [CPU, elapsed time, managed allocations and peak RSS](../../benchmarks/Mediana.DrawingComparison/results/2026-12-01/README.md) |
| SVG and TGS preview rendering | Mediana builds before and after drawing and Gaussian filter changes | [SVG and TGS](../../benchmarks/Mediana.VectorBenchmarks/RESULTS.md) · [Gaussian filters](../../benchmarks/Mediana.VectorBenchmarks/GAUSSIAN-RESULTS.md) |
| 3D rendering of six STL, OBJ and 3MF models | Render.NET at `8d2a437` | [CPU, elapsed time, managed allocations, peak RSS and identical RGBA output](results/2026-12-01-refresh/README.md#mesh-rendering-vs-rendernet) |
| Rotating 3D models | Mediana builds with different depth, normal and ambient occlusion implementations | [Per-frame timings and quality](../mesh-performance.md#repeated-rendering-during-model-rotation) |
| PNG, TIFF, PDF Flate and runtime migration | Mediana compression paths and .NET 10/11 builds | [Compression](../compression-performance.md#before-and-after) · [.NET 11](../dotnet11.md#before-and-after-measurements) |

## Measurement contract

- Compare the same input, selected streams/pages, dimensions, precision, color
  interpretation and output operation. A raw decoder result and a PNG preview
  are separate workloads. For documents fix fonts, resolution and page selection.
- Report CPU time, elapsed time and peak resident memory. Elapsed time includes
  processing and waiting. Managed allocations and peak resident memory are
  different quantities.
- Record source revision, build/runtime, reference versions, input hash, options,
  CPU topology/affinity, thread settings, output storage, repetitions and cache
  conditions. Match CPU access explicitly. The same CPU allowance does not imply
  the implementations use identical internal parallelism.
- Use at least three alternating fresh-process pairs for an initial comparison.
  Preserve individual values and report medians plus ranges. Run without other
  heavy jobs for acceptance of small performance changes. Shared-host snapshots
  describe that run, not a universal speed ratio.
- Process the whole file, every frame/sample and finalization where the case
  requires it. Short previews do not represent sustained video transcoding.
  Decode, encode, rendering, remuxing and indexing have separate operations.
- Validate all output samples outside timing. Compare lossless samples exactly;
  disclose lossy rounding and rendering differences. For encoding, record output
  size/bitrate and decoded quality alongside time. A faster low-quality encoder
  does not establish a matched-quality advantage.
- Measure CPU software paths first. Default-thread runs, fixed CPU budgets,
  hardware acceleration, startup latency and reused decoder instances are
  separate comparison series.

HEIF is the image container family; HEIC normally carries HEVC-coded images.
The first HEIC reference here is **libheif + libde265**. AVIF uses HEIF structure
with AV1 and needs its own decoder/measurement. None of these alternatives imply
a runtime dependency for Mediana.

The register is [cases.csv](cases.csv); measured medians are
[results.csv](results.csv). Update their evidence, then run
`python3 tools/format-catalog.py`. Run it with `--check` to verify the generated pages.
The [comparison runner](../../benchmarks/Mediana.MediaComparison/README.md)
preserves individual process and sample-validation records. A row enters the
summary only after its input, full operation and output observations are recorded.

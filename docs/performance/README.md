# Representative performance comparisons

The [format catalog](../formats/README.md) tracks variants and implementation.
This register tracks useful operations: an ordinary file and a difficult or long
file where they exercise different costs. It deliberately avoids a benchmark for
every extension, profile and parameter combination.

Each row names the comparison implementation. The two result columns report **CPU
time / elapsed time / peak RSS** for the same workload. CPU time is user plus
system time. Peak RSS is maximum resident process memory in decimal MB.
The linked reports identify the versions, source revisions, options and output checks.

Elapsed Δ and CPU Δ are `100 × (Mediana − reference) / reference`, calculated
from the unrounded measurements. Negative values mean lower elapsed time or CPU
use. Positive values mean higher elapsed time or CPU use. The raw medians in
[results.csv](results.csv) can be used to aggregate either metric.

The main table contains 34 workloads. The [December 1 H.264 runs](results/2026-12-01-h264/README.md)
use Mediana `47003aa3` on .NET 11. The other 32 rows come from the
[November 6 reports](results/2026-11-06-expanded/README.md), which include
30-minute decode, transcode, remux and HLS runs at revision `8ce82257` on .NET 10.
The [original four cases](results/2026-11-06/README.md) document the original
HEIC, FLAC and MP3 setup. The mesh row reports warmed JIT operation means.
Use the report and revision to group rows when calculating an average.

- [Main comparison table](#workloads)
- [Additional benchmark reports](#additional-benchmark-reports)
- [Measurement contract](#measurement-contract)

## Workloads

<!-- comparisons:start -->

| Case | Operation / representative workload | Track | Compared with | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |
| --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| <a id="avc-decode-december"></a>`avc-decode-december` | decode: December 1: decode and hash all 360 frames at 720p12 | ordinary | FFmpeg 6.1.1 | 2,409 ms / 2,410 ms / 80 MB | 1,986 ms / 1,986 ms / 35 MB | -17.6% | -17.6% | [Measurements](results/2026-12-01-h264/README.md) · All 360 YUV frame hashes match |
| <a id="avc-cabac-encode-december"></a>`avc-cabac-encode-december` | encode: December 1: encode 72 frames at 720p12 to Main/CABAC and MPEG-TS at QP26 | ordinary | FFmpeg 6.1.1 / libx264 veryfast | 386 ms / 397 ms / 81 MB | 978 ms / 979 ms / 25 MB | +146.3% | +153.3% | [Measurements](results/2026-12-01-h264/README.md) · 72 frames. Mediana 1804269 bytes and 48.29 dB PSNR. libx264 1534120 bytes and 47.77 dB PSNR |
| <a id="heic-photo-12mp"></a>`heic-photo-12mp` | decode: 12 MP real photograph to source-color RGBA8 (no ICC transform); nearest-neighbor chroma | ordinary | libheif + libde265 | 588 ms / 372 ms / 77 MB | 1,136 ms / 610 ms / 68 MB | +64.2% | +93.3% | [Measurements](results/2026-11-06/README.md) · Source-color RGBA: max error 1 byte |
| <a id="heic-photo-200mp"></a>`heic-photo-200mp` | decode: 199.76 MP real tiled photograph to source-color RGBA8 (no ICC transform); nearest-neighbor chroma | heavy | libheif + libde265 | 6,189 ms / 3,997 ms / 1127 MB | 10,930 ms / 5,601 ms / 876 MB | +40.1% | +76.6% | [Measurements](results/2026-11-06/README.md) · Source-color RGBA: max error 1 byte |
| <a id="heic-preview"></a>`heic-preview` | decode: Real ICC-profiled photograph to full-size PNG | ordinary | libheif + libde265 / heif-convert | 2,724 ms / 2,507 ms / 65 MB | 2,021 ms / 1,509 ms / 131 MB | -39.8% | -25.8% | [Measurements](results/2026-11-06-expanded/README.md) · ICC-normalized sRGB RGBA: max error 6; RMSE 0.198087; timed color policies differ |
| <a id="jpeg-photo"></a>`jpeg-photo` | decode: 2560-square baseline JPEG photograph to PNG | ordinary | libjpeg-turbo 3.1.4.1 / Pillow | 1,527 ms / 1,529 ms / 73 MB | 1,546 ms / 1,542 ms / 88 MB | +0.9% | +1.2% | [Measurements](results/2026-11-06-expanded/README.md) · RGBA8: max error 3; RMSE 0.238809; PNG sizes differ |
| <a id="jpeg-photo-progressive"></a>`jpeg-photo-progressive` | decode: 2560-square progressive JPEG photograph to PNG | ordinary | libjpeg-turbo 3.1.4.1 / Pillow | 1,577 ms / 1,577 ms / 73 MB | 1,620 ms / 1,622 ms / 128 MB | +2.8% | +2.8% | [Measurements](results/2026-11-06-expanded/README.md) · RGBA8: max error 3; RMSE 0.238809; PNG sizes differ |
| <a id="png-large"></a>`png-large` | decode: 2560-square noninterlaced RGBA photograph to PNG | heavy | FFmpeg | 1,027 ms / 1,028 ms / 130 MB | 1,298 ms / 1,291 ms / 88 MB | +25.5% | +26.4% | [Measurements](results/2026-11-06-expanded/README.md) · Every RGBA byte exact |
| <a id="webp-still"></a>`webp-still` | decode: 2560-square lossy VP8 photograph to PNG | ordinary | libwebp 1.6.0 / Pillow | 1,317 ms / 1,411 ms / 127 MB | 591 ms / 586 ms / 60 MB | -58.5% | -55.1% | [Measurements](results/2026-11-06-expanded/README.md) · RGBA8: max error 1; RMSE 0.059419; PNG sizes differ |
| <a id="webp-still-lossless"></a>`webp-still-lossless` | decode: 2560-square lossless VP8L photograph with alpha to PNG | ordinary | libwebp 1.6.0 / Pillow | 1,633 ms / 1,637 ms / 141 MB | 651 ms / 648 ms / 58 MB | -60.4% | -60.1% | [Measurements](results/2026-11-06-expanded/README.md) · Every RGBA byte exact; PNG sizes differ |
| <a id="webp-animation"></a>`webp-animation` | decode: All 177 composited frames of a 512-square lossless animation | heavy | libwebp 1.3.2 | 86 ms / 86 ms / 7 MB | 241 ms / 203 ms / 26 MB | +134.8% | +181.7% | [Measurements](results/2026-11-06-expanded/README.md) · All 177 composited RGBA frames exact |
| <a id="webp-encode"></a>`webp-encode` | encode: 2560-square photograph with alpha to lossless WebP | ordinary | libwebp 1.3.2 / cwebp | 3,508 ms / 3,509 ms / 212 MB | 1,231 ms / 1,230 ms / 146 MB | -64.9% | -64.9% | [Measurements](results/2026-11-06-expanded/README.md) · Lossless: both outputs decode exactly to source; encoded sizes differ |
| <a id="webp-encode-lossy"></a>`webp-encode-lossy` | encode: 2560-square photograph with alpha to lossy WebP; quality setting 75; source error and size measured | ordinary | libwebp 1.3.2 / cwebp | 758 ms / 772 ms / 145 MB | 1,365 ms / 1,364 ms / 117 MB | +76.7% | +80.0% | [Measurements](results/2026-11-06-expanded/README.md) · Source RGBA RMSE: reference 4.753252 / Mediana 4.361002; sizes differ; quality not matched |
| <a id="raster-pages"></a>`raster-pages` | decode: Complete single-page 2560-square RGB LZW TIFF to PNG | ordinary | FFmpeg | 615 ms / 615 ms / 121 MB | 622 ms / 713 ms / 72 MB | +15.8% | +1.3% | [Measurements](results/2026-11-06-expanded/README.md) · Single LZW TIFF page: every RGBA byte exact |
| <a id="jp2-scan"></a>`jp2-scan` | decode: 2560-square 8-bit reversible JP2 photograph with 512-square tiles | heavy | OpenJPEG 2.5.0 | 5,133 ms / 5,133 ms / 90 MB | 5,604 ms / 5,599 ms / 350 MB | +9.1% | +9.2% | [Measurements](results/2026-11-06-expanded/README.md) · Reversible tiled JP2: every RGBA byte exact |
| <a id="jbig2-scan"></a>`jbig2-scan` | decode: Complete 2048x3072 monochrome MMR text/rule page | heavy | jbig2dec 0.20 | 11 ms / 12 ms / 4 MB | 139 ms / 139 ms / 48 MB | +1055.4% | +1158.1% | [Measurements](results/2026-11-06-expanded/README.md) · Complete MMR page: every RGBA byte exact |
| <a id="flac-track"></a>`flac-track` | decode: Complete 596-second stereo film soundtrack to PCM16 WAVE | ordinary | FFmpeg | 689 ms / 587 ms / 54 MB | 2,610 ms / 2,510 ms / 28 MB | +327.5% | +279.0% | [Measurements](results/2026-11-06-expanded/README.md) · All 57262080 PCM16 samples exact |
| <a id="flac-sustained"></a>`flac-sustained` | decode: Complete 10-minute stereo stress stream to PCM16 WAVE | heavy | FFmpeg | 702 ms / 629 ms / 54 MB | 1,640 ms / 1,574 ms / 28 MB | +150.4% | +133.5% | [Measurements](results/2026-11-06/README.md) · Every PCM sample exact |
| <a id="mp3-long"></a>`mp3-long` | decode: Complete 2460.096-second 48 kHz stereo MP3 stress input to PCM16 WAVE | heavy | FFmpeg | 2,954 ms / 2,596 ms / 55 MB | 8,345 ms / 7,131 ms / 28 MB | +174.8% | +182.5% | [Measurements](results/2026-11-06/README.md) · PCM16: max error 1 unit |
| <a id="aac-multichannel"></a>`aac-multichannel` | decode: Complete 596-second AAC-LC 5.1 soundtrack in M4A to PCM16 WAVE | heavy | FFmpeg | 1,210 ms / 1,130 ms / 58 MB | 4,352 ms / 4,062 ms / 29 MB | +259.6% | +259.7% | [Measurements](results/2026-11-06-expanded/README.md) · Accuracy issue: PCM16 max error 11291; RMSE 24.194438; same sample count |
| <a id="audio-resample"></a>`audio-resample` | process: Complete 2460.096-second stereo MP3; mono downmix and 48-to-16 kHz resampling | heavy | FFmpeg / libswresample | 3,102 ms / 2,774 ms / 55 MB | 29,675 ms / 27,598 ms / 32 MB | +894.9% | +856.7% | [Measurements](results/2026-11-06-expanded/README.md) · PCM16 max error 356; RMSE 0.294830; resampling filters differ |
| <a id="avc-decode-30m"></a>`avc-decode-30m` | decode: All 43201 frames of a 30-minute 720p video; native YUV decoding plus per-frame SHA-256 | heavy | FFmpeg | 232,315 ms / 214,144 ms / 103 MB | 415,131 ms / 411,946 ms / 102 MB | +92.4% | +78.7% | [Measurements](results/2026-11-06-expanded/README.md) · All 43201 YUV frame hashes exact; timing records differ; includes hashing |
| <a id="avc-transcode-30m"></a>`avc-transcode-30m` | encode: Complete 30-minute 720p24 video-only transcode; 10 Mbit/s target; source PSNR and size measured | heavy | FFmpeg / libx264 | 448,349 ms / 249,075 ms / 143 MB | 1,345,048 ms / 1,340,327 ms / 157 MB | +438.1% | +200.0% | [Measurements](results/2026-11-06-expanded/README.md) · All 43201 frames; source YUV PSNR: reference 48.89 / Mediana 45.34 dB; quality not matched |
| <a id="remux-hls"></a>`remux-hls` | write: Complete 30-minute AVC/AAC MP4 to MPEG-TS stream copy | heavy | FFmpeg | 1,740 ms / 1,208 ms / 65 MB | 2,584 ms / 1,812 ms / 37 MB | +50.1% | +48.5% | [Measurements](results/2026-11-06-expanded/README.md) · All 43201 decoded frames and copied AAC access units exact |
| <a id="hls-segment-30m"></a>`hls-segment-30m` | write: Complete 30-minute AVC/AAC VOD segmentation; playlist and every MPEG-TS segment | heavy | FFmpeg | 2,004 ms / 1,481 ms / 96 MB | 4,446 ms / 3,365 ms / 53 MB | +127.2% | +121.8% | [Measurements](results/2026-11-06-expanded/README.md) · Complete VOD: all 43201 decoded frames and copied AAC access units exact |
| <a id="pdf-page"></a>`pdf-page` | render: Letter page with Core14 text and 540 vector rectangles at 96 DPI | ordinary | Poppler 26.05.0 | 48 ms / 48 ms / 16 MB | 83 ms / 76 ms / 107 MB | +59.0% | +72.9% | [Measurements](results/2026-11-06-expanded/README.md) · 816x1056; RGBA RMSE 12.936392; text/rasterization differs |
| <a id="pdf-scan"></a>`pdf-scan` | render: Letter page containing a 2560-square JPEG and grayscale soft mask at 96 DPI | heavy | Poppler 26.05.0 | 423 ms / 424 ms / 16 MB | 914 ms / 906 ms / 166 MB | +113.7% | +115.8% | [Measurements](results/2026-11-06-expanded/README.md) · 816x1056; RGBA RMSE 10.190034; rendering differs |
| <a id="svg-scene"></a>`svg-scene` | render: 2560-square scene; 180 gradient circles plus clipping and Gaussian blur | heavy | librsvg 2.58.0 | 1,493 ms / 1,615 ms / 180 MB | 31,727 ms / 31,414 ms / 908 MB | +1845.5% | +2024.6% | [Measurements](results/2026-11-06-expanded/README.md) · RGBA RMSE 0.896234; max error 76; rasterization differs |
| <a id="tgs-animation"></a>`tgs-animation` | render: All 180 frames of a 512-square 44-layer sticker; supersampling 1 | heavy | rlottie ea06d2f | 480 ms / 459 ms / 10 MB | 6,343 ms / 6,337 ms / 39 MB | +1281.6% | +1220.2% | [Measurements](results/2026-11-06-expanded/README.md) · All 180 frames compared; RGBA RMSE 11.438445; rendering differs |
| <a id="word-page"></a>`word-page` | render: First Letter page; paragraphs/table/photo/footer using installed DejaVu Sans at 96 DPI | ordinary | LibreOfficeDev 26.8 alpha0 | 353 ms / 436 ms / 241 MB | 1,242 ms / 1,245 ms / 168 MB | +185.7% | +252.4% | [Measurements](results/2026-11-06-expanded/README.md) · 816x1056; RGBA RMSE 50.849370; page layout differs |
| <a id="presentation-slide"></a>`presentation-slide` | render: 960x540 slide; inherited title layout plus photo and themed chart shapes | ordinary | LibreOfficeDev 26.8 alpha0 | 466 ms / 464 ms / 203 MB | 1,282 ms / 1,283 ms / 170 MB | +176.5% | +174.9% | [Measurements](results/2026-11-06-expanded/README.md) · 960x540; RGBA RMSE 14.133231; rendering differs |
| <a id="spreadsheet-read"></a>`spreadsheet-read` | read: All 400000 numeric XLSX cells including 80000 cached formulas; LE binary64 export | heavy | ExcelDataReader 3.9.0 / .NET 10 JIT | 525 ms / 520 ms / 50 MB | 357 ms / 355 ms / 20 MB | -31.7% | -32.0% | [Measurements](results/2026-11-06-expanded/README.md) · All 400000 binary64 numeric values exact; JIT reference / AOT Mediana |
| <a id="mesh-preview"></a>`mesh-preview` | render: Complete 28-mesh dog.3mf model to 512-square RGBA; warmed JIT operation mean and lifetime RSS | heavy | Render.NET | 414 ms / 346 ms / 190 MB | 468 ms / 383 ms / 232 MB | +10.7% | +13.1% | [Measurements](results/2026-11-06-expanded/README.md) · RGBA exact; warmed JIT operation mean and lifetime RSS |
| <a id="ogg-index"></a>`ogg-index` | read: Complete 1800-second Ogg Opus scan and all encoded payload bytes | heavy | FFmpeg | 611 ms / 413 ms / 54 MB | 238 ms / 172 ms / 21 MB | -58.3% | -61.0% | [Measurements](results/2026-11-06-expanded/README.md) · All 14387962 encoded payload bytes exact |

<!-- comparisons:end -->

## Additional benchmark reports

| Workload | Compared with | Results |
| --- | --- | --- |
| H.264 CABAC decode, 180 seconds and 4,323 YUV frames | FFmpeg 6.1.1 | [CPU, elapsed time, peak RSS and frame hashes](../h264-cabac-performance.md#sustained-external-decoder-comparison) |
| H.264 CABAC encode, 720p and 1080p across 12 clips | FFmpeg 6.1.1 with libx264 `veryfast`, at matched video payload size | [CPU, elapsed time, peak RSS, output size, PSNR and SSIM](../h264-encoding-matrix.md) |
| H.264 CABAC encode at measured PSNR points | FFmpeg 6.1.1 with libx264 Main/CABAC and default `veryfast` | [CPU, peak RSS, output size and PSNR](../h264-cabac-encoding.md#current-x264-comparison) |
| Complete VP8, VP9, Theora and MPEG-4 Visual decode | FFmpeg single-thread software decode | [VP8](../vp8.md#complete-decode-performance) · [VP9](../vp9.md#complete-decode-performance) · [Theora](../theora.md#complete-decode-performance) · [MPEG-4 Visual](results/2026-11-07-mpeg4/README.md) |
| HEVC motion-field storage and AV1 reconstruction kernels | Mediana builds before and after codec changes | [HEVC decode allocations](../hevc-decoding.md) · [AV1 kernel timings](../av1-sample-precision.md) |
| On-demand HLS and MJPEG decode | Mediana builds and buffer configurations | [HLS interval requests](../hls-on-demand.md#encoding-aac-audio) · [MJPEG decoding and pooling](../mjpeg.md#complete-decode-performance) |
| MP3 encoding, 30-second stereo at 192 kbit/s | FFmpeg 6.1.1 with libmp3lame | [CPU, elapsed time, peak RSS, size and SNR](../mp3-encoding.md#verification-and-measurements) |
| AAC-LC encoding on ten audio inputs | 3GPP TS 26.410 reference AAC core | [Actual bitrate and decoded SNR](../aac-reference-comparison.md#numeric-results) |
| Drawing, 111 text, table and vector workloads | ImageSharp 4.1.3, ImageSharp.Drawing 3.1.3 and Fonts 3.2.0 | [CPU, elapsed time, managed allocations and peak RSS](../../benchmarks/Mediana.DrawingComparison/results/2026-11-06/README.md) |
| SVG and TGS preview rendering | Mediana builds before and after drawing and Gaussian filter changes | [SVG and TGS](../../benchmarks/Mediana.VectorBenchmarks/RESULTS.md) · [Gaussian filters](../../benchmarks/Mediana.VectorBenchmarks/GAUSSIAN-RESULTS.md) |
| 3D rendering of six STL, OBJ and 3MF models | Render.NET at `8d2a437` | [CPU, elapsed time, managed allocations, peak RSS and identical RGBA output](../mesh-performance.md#complete-read-and-render) |
| Rotating 3D models | Mediana builds with different depth, normal and ambient occlusion implementations | [Per-frame timings and quality](../mesh-performance.md#repeated-rendering-during-model-rotation) |
| PNG, TIFF, PDF Flate and runtime migration | Mediana compression paths and .NET 10/11 builds | [Compression](../compression-performance.md#before-and-after) · [.NET 11](../dotnet11.md#before-and-after-measurements) |

## HEIC direction and chroma reconstruction

A HEIC workload identifies the operation direction and the chroma reconstruction
method separately. The decoder exposes [four reconstruction kernels](../chroma-reconstruction.md).
Bilinear is the current default. The original paired measurements explicitly use
nearest neighbor; their timings do not establish the cost of another kernel.

| Direction / stage | Method | Reconstruction / trade-off | Mediana status | Reference / measurements |
| --- | --- | --- | --- | --- |
| Decode: chroma expansion | Nearest neighbor | One sample; least filtering work, possible stepped color edges | Implemented | libheif/libde265; [paired 12 MP](#heic-photo-12mp) and [200 MP](#heic-photo-200mp); [current four-mode runs](../chroma-reconstruction.md#whole-file-measurements) |
| Decode: chroma expansion | Bilinear | Two taps per subsampled axis; smooth edges, possible color-detail blur | Implemented; default | [Complete 12 MP and 200 MP runs](../chroma-reconstruction.md#whole-file-measurements); native sample-location/edge behavior differs |
| Decode: chroma expansion | Bicubic (Catmull-Rom) | Four taps per subsampled axis; broader reconstruction, possible overshoot | Implemented | [Complete 12 MP and 200 MP runs](../chroma-reconstruction.md#whole-file-measurements); independent component-plane checks |
| Decode: chroma expansion | Lanczos3 | Six taps per subsampled axis; windowed sinc, possible ringing | Implemented | [Complete 12 MP and 200 MP runs](../chroma-reconstruction.md#whole-file-measurements); radius-three window and independent component-plane checks |
| Encode: HEVC image and HEIF writing | Separate encoder operation | Subsampling, compression and output quality need separate checks | Not implemented | Decoder results do not establish encoding support |

Nearest neighbor repeats a color sample; bilinear mixes neighboring samples;
bicubic uses a wider cubic neighborhood; Lanczos uses a windowed sinc filter.
Compare speed, memory and color-edge quality with the same chroma siting, range,
precision and color transform. The method name alone does not establish identical
filter coefficients or boundary handling. Encoding needs separate chroma
subsampling, compression quality, file-size and timing checks.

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
`python3 tools/format-catalog.py`; `--check` verifies both generated tables.
The [comparison runner](../../benchmarks/Mediana.MediaComparison/README.md)
preserves individual process and sample-validation records. A row enters the
summary only after its input, full operation and output observations are recorded.

# Additional performance reports

[Performance index](README.md) · [Measurement contract](methodology.md)

## Baseline series

The [December whole-file comparison](results/2026-12-01-refresh/README.md)
repeats 32 workloads with Mediana `9e51f1fb`. The two
[short December H.264 runs](results/2026-12-01-h264/README.md) use `47003aa3`.
The [cold HLS runs](results/2026-12-01-hls/README.md) use `7f447bdb` and
include a separate 1080×1920 result from two retained pairs. These reports
use an Intel Core i5-12450H with Ubuntu 24.04 x64 and .NET 11.

## Video codecs and transcoding

| Workload | Compared with | Results |
| --- | --- | --- |
| Original AV1 Annex B streams and 120-picture UVG Bosphorus | FFmpeg 6.1.1 and packaged Argon YUV digests | [Native verification and separate packet-read and decode measurements](results/2026-12-06-av1-annexb/README.md) |
| AV1 low-overhead OBU on Argon and UVG Bosphorus | FFmpeg 6.1.1 and packaged Argon YUV digests | [Packet integrity, output checks and paired measurements](results/2026-12-06-av1-obu/README.md) |
| Complete MKV to faststart MP4 with adaptive H.264 and AAC | Mediana 0.1.75 and FFmpeg/libx264 `veryfast` at matched PSNR | [Elapsed time, CPU, peak RSS, file size and decoded quality](results/2026-12-04-mp4-adaptive/README.md) |
| 5472×3648 H.264 AVI decode and sequential 720p MPEG-TS output | Mediana before and after decoder changes, plus FFmpeg 6.1.1 for decoding | [Elapsed time, CPU, peak RSS, decoded hashes and segment clocks](results/2026-12-05-avi-6k/README.md) |
| 5472×3648 H.264 AVI decode under three seconds and sequential 720p MPEG-TS output | Previously optimized Mediana and FFmpeg 6.1.1 for decoding | [CAVLC and SIMD timing, peak RSS and output checks](results/2026-12-05-avi-3s/README.md) |
| H.264 CAVLC coefficient run placement in AVI | Mediana before and after grouped run placement, plus FFmpeg 6.1.1 | [Decode timing, CPU, peak RSS and MPEG-TS checks](results/2026-12-05-h264-cavlc-runs/README.md) |
| H.264 CAVLC coefficient parsing and inverse reconstruction | Mediana before and after direct coefficient reads, plus FFmpeg 6.1.1 | [Decode time by resolution, CPU, peak RSS and MPEG-TS checks](results/2026-12-05-h264-coefficient-windows/README.md) |
| H.264 CABAC decode, 180 seconds and 4,323 YUV frames | FFmpeg 6.1.1 | [CPU, elapsed time, peak RSS and frame hashes](../h264-cabac-performance.md#sustained-external-decoder-comparison) |
| H.264 CABAC encode, 720p and 1080p across 12 clips | FFmpeg 6.1.1 with libx264 `veryfast`, at matched video payload size | [CPU, elapsed time, peak RSS, output size, PSNR and SSIM](results/2026-12-01-h264-matrix/README.md) |
| H.264 Fast/CABAC encode at measured PSNR points | FFmpeg 6.1.1 with libx264 Main/CABAC and default `veryfast` | [CPU, elapsed time, peak RSS, output size and PSNR](results/2026-12-01-cabac/README.md) |
| Complete VP8, VP9, Theora and MPEG-4 Visual decode | FFmpeg 6.1.1 single-thread software decode | [CPU, elapsed time, peak RSS and output checks for 12 inputs](results/2026-12-01-video-codecs/README.md) |
| Complete VP9 Profiles 1–3 decode on Foreman and Bosphorus | Mediana before and after SIMD motion interpolation, plus FFmpeg 6.1.1 | [Decoder profiles, timings, peak RSS and native frame hashes](results/2026-12-06-vp9-sustained/README.md) |
| Complete VP9 Profiles 1–3 decode with shared deblocking geometry and thresholds | Mediana before and after the filter change, plus FFmpeg 6.1.1 | [Filter profiles, timings, peak RSS and native frame hashes](results/2026-12-06-vp9-loop-filter/README.md) |
| VP9 Profile 0 on all 214 FATE WebM inputs | Mediana and FFmpeg 6.1.1 with two segmentation regressions measured separately | [Inventory, timing checks and paired measurements](results/2026-12-06-vp9-fate-profile0/README.md) |
| Complete ITU AVC Annex B vectors from Constrained Baseline through High 4:2:2 | FFmpeg 6.1.1 and packaged reconstructed YUV | [CPU, elapsed time, peak RSS and native frame checks](results/2026-12-06-avc-itu/README.md) |
| ITU AVC Professional Profiles | FFmpeg 6.1.1 | [38-stream inventory and four paired High 10 / High 4:2:2 Intra measurements](results/2026-12-06-avc-itu-professional/README.md) |
| ITU AVC 14-bit 4:4:4 with jointly coded planes | FFmpeg 6.1.1 | [CAVLC Intra, High 4:4:4 Intra and Predictive decode](results/2026-12-06-avc-itu-444-14bit/README.md) |
| FATE 9-bit AVC 4:2:0, 4:2:2 and 4:4:4 | FFmpeg 6.1.1 | [Native samples, stream reinitialization and paired decode performance](results/2026-12-06-avc-fate-9bit/README.md) |
| H.264 MBAFF with constrained intra chroma DC | Mediana before and after the correction, plus FFmpeg 6.1.1 and ITU YUV | [Timing, native frame validation and AVC inventory recheck](results/2026-12-06-avc-mbaff-chroma-dc/README.md) |
| Complete MPEG-4 Visual quarter-sample decode | Mediana before and after vector filtering, plus FFmpeg 6.1.1 | [CPU profiles, elapsed time, peak RSS and output validation](results/2026-12-06-mpeg4-quarter-sample/README.md) |
| HEVC motion-field storage and AV1 reconstruction kernels | Mediana builds before and after codec changes | [HEVC decode allocations](../hevc-decoding.md) · [AV1 kernel timings](../av1-sample-precision.md) |
| MJPEG decoding and pooling | Mediana buffer configurations | [Complete decode performance](../mjpeg.md#complete-decode-performance) |

## Streaming

| Workload | Compared with | Results |
| --- | --- | --- |
| Repeated six-second MKV to MPEG-TS transcodes | Reopening the input versus using one indexed session | [Source bytes, seeks, CPU and elapsed time](results/2026-12-05-matroska-indexed-intervals/README.md) |
| On-demand HLS | Mediana builds and buffer configurations | [HLS interval requests](../hls-on-demand.md#encoding-aac-audio) |

## Audio

| Workload | Compared with | Results |
| --- | --- | --- |
| MP3 encoding, two 30-second stereo inputs at 192 kbit/s | FFmpeg 6.1.1 with libmp3lame | [CPU, elapsed time, peak RSS, size and SNR](results/2026-12-01-mp3/README.md) |
| AAC-LC encoding on ten audio inputs | 3GPP TS 26.410 reference AAC core | [Actual bitrate and decoded SNR](../aac-reference-comparison.md#numeric-results) |

## Drawing, rendering and compression

| Workload | Compared with | Results |
| --- | --- | --- |
| Drawing, 111 text, table and vector workloads | ImageSharp 4.1.3, ImageSharp.Drawing 3.1.3 and Fonts 3.2.0 | [CPU, elapsed time, managed allocations and peak RSS](../../benchmarks/Mediana.DrawingComparison/results/2026-12-01/README.md) |
| SVG and TGS preview rendering | Mediana builds before and after drawing and Gaussian filter changes | [SVG and TGS](../../benchmarks/Mediana.VectorBenchmarks/RESULTS.md) · [Gaussian filters](../../benchmarks/Mediana.VectorBenchmarks/GAUSSIAN-RESULTS.md) |
| 3D rendering of six STL, OBJ and 3MF models | Render.NET at `8d2a437` | [CPU, elapsed time, managed allocations, peak RSS and identical RGBA output](results/2026-12-01-refresh/README.md#mesh-rendering-vs-rendernet) |
| Rotating 3D models | Mediana builds with different depth, normal and ambient occlusion implementations | [Per-frame timings and quality](../mesh-performance.md#repeated-rendering-during-model-rotation) |
| PNG, TIFF, PDF Flate and runtime migration | Mediana compression paths and .NET 10/11 builds | [Compression](../compression-performance.md#before-and-after) · [.NET 11](../dotnet11.md#before-and-after-measurements) |

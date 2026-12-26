# Video codec reports

[Performance index](README.md) · [All reports](reports.md) · [AV1 reports](reports-av1.md)

| Workload | Compared with | Results |
| --- | --- | --- |
| MPEG-1 and MPEG-2 video delivery | PLMpegSharp, FFmpeg and earlier Mediana | [First picture, complete streams and reordering](results/2026-12-15-mpeg-low-delay/README.md) |
| Packed RGB and NV12 to I420, BGR and VP8 | SIPSorcery 10.0.22 and earlier Mediana | [Frame preparation, quality, CPU, memory and packet checks](results/2026-12-15-camera-input/README.md) |
| VP8 encoding of progressive I420 sequences | SIPSorcery.VP8 10.0.22 | [Matched quality, payload bytes, CPU time, allocations and two independent decode checks](results/2026-12-15-vp8-encode/README.md) |
| VP8 WebM encoding of the repository alternate-reference fixture | FFmpeg 6.1.1 / libvpx | [Paired CPU, elapsed time, peak RSS, WebM size and decoded PSNR](results/2026-12-26-vp8-encode/README.md) |
| DNxHD and DNxHR in FATE, FFmpeg Samples and Xiph | FFmpeg 6.1.1 | [Decode-only CPU and RSS, native sample comparisons and complete frame clocks](results/2026-12-14-vc3/README.md) |
| FFVHUFF AVI on FATE and Xiph | FFmpeg 6.1.1 and earlier Mediana | [Decode-only runs, frame hashes, clocks and CPU profiles](results/2026-12-12-ffvhuff-avi/README.md) |
| Lagarith AVI on FATE and FFmpeg Samples | FFmpeg 6.1.1 and earlier Mediana | [Complete frame comparisons, AVI picture holds, CPU profiles and process timings](results/2026-12-12-lagarith-avi/README.md) |
| Classic Ut Video AVI on FATE and Xiph | FFmpeg 6.1.1 and earlier Mediana | [Full native frame comparisons, CPU profiles, elapsed time and peak RSS](results/2026-12-12-ut-video/README.md) |
| Classic HuffYUV versions 1 and 2 in AVI | FFmpeg 6.1.1 HuffYUV | [Native frame hashes, clocks, CPU and peak RSS](results/2026-12-12-huffyuv-avi/README.md) |
| FFV1 range and Golomb–Rice decoding on Xiph sequences | FFmpeg 6.1.1 and earlier Mediana | [CPU sampling, full-frame hashes, timing, CPU and peak RSS](results/2026-12-12-ffv1-entropy-decoding/README.md) |
| FFV1 Video for Windows Matroska and shared CRC on FFmpeg Samples and Xiph | FFmpeg 6.1.1 and earlier Mediana | [Exact samples, timing, CPU, memory and recorded CRC failures](results/2026-12-12-ffv1-vfw-crc/README.md) |
| FFV1 v3 Matroska encoding and decoding on three Xiph sequences | FFmpeg 6.1.1 and earlier Mediana | [Lossless picture hashes, seek, clocks, file and payload sizes, CPU and peak RSS](results/2026-12-12-ffv1-matroska/README.md) |
| ProRes 422 Standard MOV encoding on Xiph Aerial and Dancers | FFmpeg 6.1.1 / prores_ks and earlier Mediana | [Complete timing, native samples and separately matched quality and size](results/2026-12-10-prores-encode/README.md) |
| Complete VP8, VP9, Theora and MPEG-4 Visual decode | FFmpeg 6.1.1 single-thread software decode | [CPU, elapsed time, peak RSS and output checks for 12 inputs](results/2026-12-01-video-codecs/README.md) |
| VP8 alpha WebM and regular VP8 on FATE | FFmpeg 6.1.1 / libvpx and earlier Mediana | [YUVA reconstruction, 17 IVF inputs and paired performance](results/2026-12-10-vp8-fate-alpha/README.md) |
| VP8 luma-only alpha reconstruction on FATE and Xiph 720p50 and 1080p50 | FFmpeg 6.1.1 / libvpx and earlier Mediana | [Paired CPU and memory, native output checks, and profile](results/2026-12-10-vp8-luma-alpha/README.md) |
| VP8 SIMD sub-pixel interpolation on ordinary and alpha FATE and Xiph video | FFmpeg 6.1.1 / libvpx and earlier Mediana | [Six paired workloads, native sample checks and CPU profile](results/2026-12-10-vp8-motion/README.md) |
| VP8 SIMD loop filtering on ordinary and alpha FATE and Xiph video | FFmpeg 6.1.1 / libvpx and earlier Mediana | [Paired CPU, peak memory, native output and filter profile](results/2026-12-10-vp8-loop-filter/README.md) |
| VP9 Profile 0 with alpha in WebM on Xiph and fixture inputs | FFmpeg 6.1.1 / libvpx-vp9 | [Four native planes, clocks, CPU and peak memory](results/2026-12-10-vp9-alpha/README.md) |
| VP9 luma-only alpha on three Xiph workloads and opaque controls | Earlier Mediana and FFmpeg 6.1.1 | [Paired CPU, memory, native output and FATE checks](results/2026-12-10-vp9-luma-alpha/README.md) |
| VP8 and VP9 in AVI on FFmpeg Samples and a generated input | FFmpeg 6.1.1 / libvpx and libvpx-vp9 | [Complete native decode, AVI clocks and process measurements](results/2026-12-10-avi-vpx/README.md) |
| Complete VP9 Profiles 1–3 decode on Foreman and Bosphorus | Mediana before and after SIMD motion interpolation, plus FFmpeg 6.1.1 | [Decoder profiles, timings, peak RSS and native frame hashes](results/2026-12-06-vp9-sustained/README.md) |
| Complete VP9 Profiles 1–3 decode with shared deblocking geometry and thresholds | Mediana before and after the filter change, plus FFmpeg 6.1.1 | [Filter profiles, timings, peak RSS and native frame hashes](results/2026-12-06-vp9-loop-filter/README.md) |
| VP9 Profile 0 on all 214 FATE WebM inputs | Mediana and FFmpeg 6.1.1 with two segmentation regressions measured separately | [Inventory, timing checks and paired measurements](results/2026-12-06-vp9-fate-profile0/README.md) |
| VP9 packed multiply-add interpolation on Xiph and UVG | Earlier Mediana and FFmpeg 6.1.1 | [Eight- to twelve-bit workloads, four-plane output and native CPU profiles](results/2026-12-10-vp9-interpolation/README.md) |
| Original FATE VP9 WebM with HDR10+ packet metadata | FFmpeg 6.1.1 VP9 | [Native frame, timestamp, packet bytes and CLI output](results/2026-12-10-webm-hdr10-plus/README.md) |
| Complete MPEG-4 Visual quarter-sample decode | Mediana before and after vector filtering, plus FFmpeg 6.1.1 | [CPU profiles, elapsed time, peak RSS and output validation](results/2026-12-06-mpeg4-quarter-sample/README.md) |
| HEVC motion-field storage | Mediana builds before and after codec changes | [HEVC decode allocations](../hevc-decoding.md) |
| Complete HEVC Main 10 PCM conformance input | FFmpeg 6.1.1 and the ITU native sample digest | [PCM frame hashes, timings and ordinary Main 10 regression](results/2026-12-10-hevc-itu-pcm/README.md) |
| HEVC dependent segments from ITU and FATE | FFmpeg 6.1.1 and the ITU native sample digests | [Frame hashes, clocks and paired measurements for WPP and tiles](results/2026-12-10-hevc-dependent/README.md) |
| HEVC motion interpolation on ITU and Foreman | Mediana before and after the filter change, plus FFmpeg 6.1.1 | [CPU samples, complete decode timings, RSS and frame checks](results/2026-12-10-hevc-interpolation/README.md) |
| HEVC interpolation sample storage on ITU, Foreman and Xiph Crowd Run | Mediana before and after the sample storage change, plus FFmpeg 6.1.1 | [Main and Main 10 timings, RSS and frame checks](results/2026-12-10-hevc-short-interpolation/README.md) |
| HEVC sample adaptive offset filtering on ITU, FATE and Xiph | Mediana before and after the filter change, plus FFmpeg 6.1.1 | [Paired measurements, decode profile and native sample checks](results/2026-12-10-hevc-sao/README.md) |
| HEVC Annex B on ITU, FATE and Xiph | FFmpeg 6.1.1 and ITU native sample digests | [Corpus coverage and paired complete decode](results/2026-12-10-hevc-annexb/README.md) |
| HEVC Annex B on all 188 FATE inputs and ITU temporal-layer streams | FFmpeg 6.1.1, ITU native sample digests and earlier Mediana | [Per-input coverage and temporal reference measurements](results/2026-12-10-hevc-fate/README.md) |
| HEVC display order and coded sequence boundaries | FFmpeg 6.1.1, ITU native sample digests and earlier Mediana | [FATE coverage and paired decode](results/2026-12-10-hevc-sequence-boundaries/README.md) |
| HEVC Range Extensions 4:2:2 and 4:4:4 | FFmpeg 6.1.1, ITU streams and earlier Mediana | [FATE and ITU coverage and paired decode](results/2026-12-10-hevc-rext/README.md) |
| HEVC Range Extensions residual coding | FFmpeg 6.1.1, ITU native sample digests and earlier Mediana | [RDPCM, transform skip and complete RExt coverage](results/2026-12-10-hevc-rext-residual/README.md) |
| HEVC twelve-bit decoding and extended transform precision | FFmpeg 6.1.1, ITU native sample digests and earlier Mediana | [Twelve-bit decode and extended-range verification](results/2026-12-10-hevc-depth/README.md) |
| HEVC monochrome video decoding | FFmpeg 6.1.1, ITU native sample digests and earlier Mediana | [Eight-, ten- and twelve-bit decode and Xiph timing](results/2026-12-10-hevc-monochrome/README.md) |
| HEVC High Throughput video decoding | HM 18.0, FFmpeg 6.1.1 and ITU reconstruction digests | [Aligned CABAC bypass, complete corpus checks and Xiph timing](results/2026-12-10-hevc-high-throughput/README.md) |
| HEVC fourteen- and sixteen-bit video decoding | High-bit-depth HM 18.0 and published ITU reconstruction digests | [Wide transform and prediction, complete corpus checks and Xiph timings](results/2026-12-10-hevc-wide/README.md) |
| HEVC video with different luma and chroma precision | High-bit-depth HM 18.0 and published ITU reconstruction digests | [Mixed-precision output, corpus checks and timings](results/2026-12-10-hevc-mixed-depth/README.md) |
| Legacy HEVC parameter declarations on FATE | FFmpeg 6.1.1 and earlier Mediana | [Full corpus, paired decode and performance controls](results/2026-12-10-hevc-fate-legacy/README.md) |
| HEVC component precisions from eight through sixteen bits | High-bit-depth HM 18.0, published ITU digests and FFmpeg 6.1.1 | [Odd precision coverage, complete corpus checks and paired measurements](results/2026-12-10-hevc-precision-range/README.md) |
| HEVC motion fields and deblocking on AMP, Crowd Run and controls | Earlier Mediana and FFmpeg 6.1.1 | [CPU profiles, paired decode and FATE verification](results/2026-12-10-hevc-deblocking/README.md) |
| Direct HEVC interpolation reads and reused filter coefficients | Earlier Mediana and FFmpeg 6.1.1 | [Complete decode timings, CPU profiles and FATE verification](results/2026-12-10-hevc-interpolation-rows/README.md) |
| HEVC version 1 SPS and PPS extensions in FATE | HM 10.0 and published ITU reconstruction digests | [Native sample checks, complete decode timings and FATE coverage](results/2026-12-10-hevc-v1-extensions/README.md) |
| Base-view HEVC on ITU multi-view inputs | FFmpeg 6.1.1, FFmpeg 8.0 and published ITU reconstruction digests | [Base-view benchmarks, MP4 timing and FATE verification](results/2026-12-10-hevc-base-layer/README.md) |
| HEVC intra reference reads and vector reconstruction stores | Earlier Mediana and FFmpeg 6.1.1 | [Paired complete decode and native sample checks](results/2026-12-10-hevc-reconstruction/README.md) |
| MJPEG AVI encoding on Xiph Aerial and Dancers | FFmpeg 6.1.1 and earlier Mediana | [CPU, memory, decoded quality and AVI sizes](results/2026-12-10-mjpeg-encode/README.md) |
| MJPEG AVI encoding with per-picture Huffman tables | FFmpeg 6.1.1 and standard Mediana tables | [CPU, RSS, AVI size and exact decoded sample comparison](results/2026-12-10-mjpeg-huffman/README.md) |
| MJPEG decoding and pooling | Mediana buffer configurations | [Complete decode performance](../mjpeg.md#complete-decode-performance) |

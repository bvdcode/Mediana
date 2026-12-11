# AV1 reports

[Performance index](README.md) · [All reports](reports.md) ·
[AV1 Main workloads](video-av1.md) · [AV1 High, Professional and scalable workloads](video-av1-profiles.md)

## Main profile and elementary streams

| Workload | Compared with | Results |
| --- | --- | --- |
| AV1 Main encoding with the second spatial motion candidate | FFmpeg 6.1.1 / libaom and earlier Mediana | [Separate quality and size comparisons with a libaom partition control](results/2026-12-10-av1-near-motion/README.md) |
| AV1 Main encoding with quarter-sample motion on Xiph and UVG | FFmpeg 6.1.1 / libaom and whole-sample Mediana | [Matched-PSNR and matched-payload comparisons](results/2026-12-10-av1-subpixel-encode/README.md) |
| AV1 Main encoding with periodic key pictures | FFmpeg 6.1.1 / libaom and Mediana independent-picture encoding | [Matched-size and matched-PSNR measurements](results/2026-12-10-av1-inter-encode/README.md) |
| Quantized AV1 Main MP4 on Xiph Foreman, Xiph Ducks Take Off and UVG Bosphorus | FFmpeg 6.1.1 / libaom | [Independent quality and payload comparisons](results/2026-12-10-av1-quantized-encode/README.md) |
| AV1 Main lossless intra encoder on Xiph Foreman, Xiph Ducks Take Off and UVG Bosphorus | FFmpeg 6.1.1 / libaom and earlier Mediana | [Paired timings, OBU size and exact decoded sample verification](results/2026-12-10-av1-lossless-encode/README.md) |
| AV1 Main 8-bit encoder reference on UVG Bosphorus and Xiph Ducks Take Off | FFmpeg 6.1.1 / libaom | [CPU, elapsed time, peak RSS, compressed size, PSNR and SSIM](results/2026-12-10-av1-encode-reference/README.md) |
| Original AV1 Annex B streams and 120-picture UVG Bosphorus | FFmpeg 6.1.1 and packaged Argon YUV digests | [Native verification and separate packet-read and decode measurements](results/2026-12-06-av1-annexb/README.md) |
| AV1 low-overhead OBU on Argon and UVG Bosphorus | FFmpeg 6.1.1 and packaged Argon YUV digests | [Packet integrity, output checks and paired measurements](results/2026-12-06-av1-obu/README.md) |
| Argon AV1 with redundant frame headers | AOMedia `aomdec` 3.8.2, packaged Argon YUV digests and earlier Mediana | [Native YUV comparisons and Bosphorus regression](results/2026-12-06-av1-redundant-header/README.md) |
| Argon AV1 with circular order hints and compound temporal motion | AOMedia `aomdec` 3.8.2, packaged Argon YUV digests and earlier Mediana | [Complete decode and remaining scalable operating points](results/2026-12-06-av1-motion-order-hint/README.md) |
| Complete Argon Core, Special, low-overhead and profile-switching groups | AOMedia `aomdec` 3.8.2 and packaged Argon YUV digests | [2,763 original streams and 29,811 matching pictures](results/2026-12-10-av1-argon-inventory/README.md) |
| Complete Argon Stress groups | Packaged Argon YUV digests | [252 original streams and 14,500 matching pictures](results/2026-12-10-av1-argon-inventory/README.md#coded-row-decoder-stress-checkpoint) |
| Argon chroma-from-luma across the coded picture edge | AOMedia `aomdec` 3.8.2, packaged Argon YUV digests and earlier Mediana | [Corrected pixel output and paired process measurements](results/2026-12-10-av1-cfl-frame-edge/README.md) |
| AV1 deblocking edge traversal and sample reads on Xiph, UVG and Main 10 motion | FFmpeg 6.1.1 / libdav1d and earlier Mediana | [Five paired inputs and a full-process profile](results/2026-12-10-av1-filter-traversal/README.md) |
| AV1 row-based Wiener restoration and combined effect on Main 10 | FFmpeg 6.1.1 / libdav1d and earlier Mediana | [Five paired inputs and combined 600-picture comparison](results/2026-12-10-av1-wiener-rows/README.md) |
| AV1 deblocking on UVG Bosphorus, Xiph Foreman and Main 10 motion | FFmpeg 6.1.1 / libdav1d and earlier Mediana | [Paired measurements and CPU profile](results/2026-12-10-av1-deblocking/README.md) |
| AV1 compound subpixel prediction on UVG Bosphorus, Xiph Foreman, Main 10 motion and Xiph Hearthstone | FFmpeg 6.1.1 / libdav1d and earlier Mediana | [Paired measurements and CPU profile](results/2026-12-10-av1-compound-rows/README.md) |
| Direct IVF decode on FFmpeg FATE and UVG Bosphorus | FFmpeg 6.1.1 / libdav1d | [Native frames, presentation times and paired process measurements](results/2026-12-10-ivf-fate/README.md) |
| FATE AV1 low-overhead OBU, Annex B and Matroska with enhancement data | FFmpeg 6.1.1 / libdav1d | [41 exact base pictures, Matroska packet side data and paired measurements](results/2026-12-10-av1-fate-framing/README.md) |
| Sustained AV1 Main 10 decoding on Xiph Netflix Dinner Scene | FFmpeg 6.1.1 / libdav1d 1.4.1 | [600 exact 720p30 native frames and timings](results/2026-12-10-av1-main10-dinner-scene/README.md) |
| AV1 reconstruction with empty residuals and DC-only DCT | FFmpeg 6.1.1 / libdav1d and earlier Mediana | [Four paired workloads, CPU profile and Argon/FATE checks](results/2026-12-10-av1-sparse-residual/README.md) |
| Four-column inverse DCT on AV1 video and 4K AVIF | FFmpeg 6.1.1 / libdav1d, libavif 1.4.2 and earlier Mediana | [Six paired workloads, CPU profile and corpus checks](results/2026-12-10-av1-column-dct/README.md) |
| Inverse transforms bounded by coded AV1 coefficient rows | FFmpeg 6.1.1 / libdav1d, libavif 1.4.2 and earlier Mediana | [Six paired workloads, CPU profile and corpus checks](results/2026-12-10-av1-coded-rows/README.md) |
| AV1 reconstruction kernels | Mediana builds before and after kernel changes | [AV1 kernel timings](../av1-sample-precision.md) |

## Extended profiles and scalability

| Workload | Compared with | Results |
| --- | --- | --- |
| Scalable AV1 on Argon | AOMedia `aomdec` 3.8.2 and packaged YUV digests | [Layer output, operating-point selection and timing](results/2026-12-06-av1-scalability/README.md) |
| AV1 Professional monochrome and twelve-bit 4:2:0 on Argon | AOMedia `aomdec` 3.8.2, packaged YUV digests and earlier Mediana | [Coverage, paired process measurements and Main 10 regression](results/2026-12-06-av1-professional-420/README.md) |
| AV1 High and Professional 4:2:2, 4:4:4 and planar RGB on Argon | AOMedia `aomdec` 3.8.2, packaged native digests and earlier Mediana | [Coverage, native output and paired process measurements](results/2026-12-06-av1-extended-chroma/README.md) |
| Argon Core, Special and profile-switching streams | AOMedia `aomdec` 3.8.2, packaged native digests and earlier Mediana | [127-stream coverage and Annex B sequence boundaries](results/2026-12-09-av1-argon-core/README.md) |
| Argon large-scale tile lists | AOMedia light-field decoder and packaged YUV1D digests | [571 original streams and nine paired measurements](results/2026-12-10-av1-argon-tile-lists/README.md) |
| Warped motion in ordinary AV1 and Argon tile lists | Earlier Mediana, AOMedia light-field decoder and packaged YUV1D digests | [Vector filtering, paired measurements and conformance](results/2026-12-10-av1-warp-prediction/README.md) |
| Sustained High RGB and Professional 4:2:2 decode on Xiph Hearthstone | FFmpeg 6.1.1 with libdav1d 1.4.1 | [300-picture 720p30 comparisons by profile](results/2026-12-10-av1-xiph-extended/README.md) |

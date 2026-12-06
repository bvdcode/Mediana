# Video codec reports

[Performance index](README.md) · [All reports](reports.md)

| Workload | Compared with | Results |
| --- | --- | --- |
| Original AV1 Annex B streams and 120-picture UVG Bosphorus | FFmpeg 6.1.1 and packaged Argon YUV digests | [Native verification and separate packet-read and decode measurements](results/2026-12-06-av1-annexb/README.md) |
| AV1 low-overhead OBU on Argon and UVG Bosphorus | FFmpeg 6.1.1 and packaged Argon YUV digests | [Packet integrity, output checks and paired measurements](results/2026-12-06-av1-obu/README.md) |
| Argon AV1 with redundant frame headers | AOMedia `aomdec` 3.8.2, packaged Argon YUV digests and earlier Mediana | [Native YUV comparisons and Bosphorus regression](results/2026-12-06-av1-redundant-header/README.md) |
| Argon AV1 with circular order hints and compound temporal motion | AOMedia `aomdec` 3.8.2, packaged Argon YUV digests and earlier Mediana | [Complete decode and remaining scalable operating points](results/2026-12-06-av1-motion-order-hint/README.md) |
| Scalable AV1 on Argon | AOMedia `aomdec` 3.8.2 and packaged YUV digests | [Layer output, operating-point selection and timing](results/2026-12-06-av1-scalability/README.md) |
| Complete VP8, VP9, Theora and MPEG-4 Visual decode | FFmpeg 6.1.1 single-thread software decode | [CPU, elapsed time, peak RSS and output checks for 12 inputs](results/2026-12-01-video-codecs/README.md) |
| Complete VP9 Profiles 1–3 decode on Foreman and Bosphorus | Mediana before and after SIMD motion interpolation, plus FFmpeg 6.1.1 | [Decoder profiles, timings, peak RSS and native frame hashes](results/2026-12-06-vp9-sustained/README.md) |
| Complete VP9 Profiles 1–3 decode with shared deblocking geometry and thresholds | Mediana before and after the filter change, plus FFmpeg 6.1.1 | [Filter profiles, timings, peak RSS and native frame hashes](results/2026-12-06-vp9-loop-filter/README.md) |
| VP9 Profile 0 on all 214 FATE WebM inputs | Mediana and FFmpeg 6.1.1 with two segmentation regressions measured separately | [Inventory, timing checks and paired measurements](results/2026-12-06-vp9-fate-profile0/README.md) |
| Complete MPEG-4 Visual quarter-sample decode | Mediana before and after vector filtering, plus FFmpeg 6.1.1 | [CPU profiles, elapsed time, peak RSS and output validation](results/2026-12-06-mpeg4-quarter-sample/README.md) |
| HEVC motion-field storage and AV1 reconstruction kernels | Mediana builds before and after codec changes | [HEVC decode allocations](../hevc-decoding.md) · [AV1 kernel timings](../av1-sample-precision.md) |
| MJPEG decoding and pooling | Mediana buffer configurations | [Complete decode performance](../mjpeg.md#complete-decode-performance) |

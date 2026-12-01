# HEIC chroma reconstruction · December 1, 2026

Mediana `9e51f1fb` · Intel Core i5-12450H, two P cores (logical CPUs `0,6`) ·
Ubuntu 24.04.5 LTS x64, Linux 6.8.0-149 · 39 GiB RAM ·
.NET 11.0.0 Release Native AOT.

Each process decodes the complete primary image and writes its source-color
RGBA8 to tmpfs. Three fresh runs per mode use a warm input cache and reverse
filter order on the second run. CPU, elapsed and peak RSS are process medians.
CPU Δ and elapsed Δ are relative to nearest-neighbor on the same photograph.

| Image | Filter | CPU | Elapsed | Peak RSS | Elapsed Δ | CPU Δ |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 4,000 × 3,000 | nearest | 1.753 s | 1.166 s | 68.0 MB | 0.0% | 0.0% |
| 4,000 × 3,000 | bilinear | 2.080 s | 1.197 s | 68.3 MB | +2.6% | +18.7% |
| 4,000 × 3,000 | bicubic | 2.035 s | 1.162 s | 68.7 MB | -0.3% | +16.1% |
| 4,000 × 3,000 | lanczos3 | 2.215 s | 1.210 s | 68.6 MB | +3.8% | +26.4% |
| 16,320 × 12,240 | nearest | 17.245 s | 12.026 s | 875.1 MB | 0.0% | 0.0% |
| 16,320 × 12,240 | bilinear | 19.247 s | 11.464 s | 872.3 MB | -4.7% | +11.6% |
| 16,320 × 12,240 | bicubic | 20.839 s | 16.203 s | 875.1 MB | +34.7% | +20.8% |
| 16,320 × 12,240 | lanczos3 | 24.786 s | 14.300 s | 874.2 MB | +18.9% | +43.7% |

For all eight image/filter combinations the complete RGBA8 hashes match
November. The [main table](../../README.md#heic-photo-12mp) compares the
nearest-neighbor rows with libheif and libde265 on the same two files.

[Individual timings and output hashes](measurements.jsonl) ·
[CPU affinity, build and input SHA-256](metadata.json) ·
[November phase-table comparison](../../../chroma-reconstruction.md#whole-file-measurements)

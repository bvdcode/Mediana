# AV1 sparse residual reconstruction

[AV1 reports](../../reports-av1.md) · [Previous compound prediction measurements](../2026-12-10-av1-compound-rows/README.md)

Blocks whose transform has no coded coefficients retain the prediction
and publish their transform and coefficient contexts. A DCT with a single
coded DC coefficient produces a constant residual. Mediana evaluates the
rectangular normalization, row rounding and column rounding once. The
dense transform remains the path for other coefficient layouts.
[AV1 inverse transform](https://aomediacodec.github.io/av1-spec/#inverse-transform-process) ·
[AOMedia sparse transform kernels](https://aomedia.googlesource.com/aom/+/refs/tags/v3.8.2/av1/common/x86/av1_inv_txfm_avx2.c)

## Mediana before and after

Three alternating fresh-process pairs run on logical CPUs 2 and 4
of an Intel Core i5-12450H. Both Linux x64 .NET 11 Native AOT builds
read each MP4 to EOF and write native frame hashes. All 864 frames,
presentation timestamps and durations match in each repetition.
The process metrics are medians. The final column lists each build's CPU
range. Conformance and profiling processes use
separate cores during part of this series.

| Input | `2b810fe3` CPU / elapsed / peak RSS | `05573442` CPU / elapsed / peak RSS | CPU change | CPU ranges before / after |
| --- | ---: | ---: | ---: | ---: |
| UVG Bosphorus, 1920×1080 | 10.388 s / 10.380 s / 68.7 MB | 9.132 s / 9.191 s / 68.6 MB | -12.1% | 9.370–10.555 s / 8.786–10.052 s |
| Xiph Foreman, CIF | 2.906 s / 2.891 s / 23.1 MB | 2.904 s / 2.884 s / 24.9 MB | -0.1% | 2.904–3.325 s / 2.868–3.276 s |
| Motion sequence, 960×540, 10-bit | 2.287 s / 2.279 s / 40.6 MB | 2.110 s / 2.105 s / 40.5 MB | -7.8% | 2.187–2.585 s / 2.036–2.319 s |
| Xiph Hearthstone, 720p High RGB | 11.276 s / 11.360 s / 91.0 MB | 10.093 s / 10.075 s / 90.8 MB | -10.5% | 11.080–13.109 s / 9.809–11.836 s |

CPU falls by 4.8–12.1% in the individual Bosphorus pairs, 6.9–10.3%
on the 10-bit motion sequence and 9.7–11.5% on Hearthstone. The
Foreman pairs stay within 1.5%.

[Measurements](before-after-measurements.jsonl) · [Frame checks](before-after-validation.jsonl) ·
[Commands and binary identities](before-after-metadata.json)

## FFmpeg comparison

Three further pairs use the same inputs and affinity. FFmpeg 6.1.1 uses
libdav1d with two decoder threads and one output thread. All native
frame hashes and clocks match in each pair. The process metrics are medians.

| Input | Frames | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / FFmpeg CPU |
| --- | ---: | ---: | ---: | ---: |
| UVG Bosphorus, 1920×1080 | 120 | 1.735 s / 1.138 s / 137.5 MB | 8.854 s / 8.847 s / 68.6 MB | 5.10× |
| Xiph Foreman, CIF | 300 | 0.477 s / 0.283 s / 58.5 MB | 2.851 s / 2.840 s / 23.3 MB | 5.98× |
| Motion sequence, 960×540, 10-bit | 144 | 0.935 s / 0.697 s / 93.9 MB | 2.024 s / 2.022 s / 42.2 MB | 2.16× |
| Xiph Hearthstone, 720p High RGB | 300 | 5.581 s / 4.534 s / 166.2 MB | 9.853 s / 9.834 s / 90.7 MB | 1.77× |

[Measurements](measurements.jsonl) · [Frame checks](validation.jsonl) ·
[Commands and input fingerprints](metadata.json)

## CPU profile and regression checks

Two alternating profile runs per build sample the leaf symbols of the
Native AOT executable. The four runs use logical CPU 0 and the nominal
2,503 µs CPU interval. Every run writes the same 120 frame hashes and
presentation clocks. The inverse transform accounts for
2,331 of 8,689 samples before the change and
2,045 of 8,332 afterward. [CPU profile](profile.json)

The 613 AV1 tests pass with hardware intrinsics enabled and disabled.
The DC-only transform matches the full transform across all 19 transform
geometries at 8, 10 and 12 bits. All 499 shown pictures across 54 Argon
inputs match the packaged digests. All 337 pictures and PTS on the 17
FATE AV1 IVF inputs match FFmpeg.
[Argon checks](argon-regression.jsonl) · [Argon metadata](argon-regression.metadata.json) ·
[FATE checks](fate-validation.jsonl) · [FATE metadata](fate-metadata.json)

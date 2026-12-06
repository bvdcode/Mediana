# Direct CAVLC coefficient windows and inverse reconstruction

The input is a 5472×3648 progressive H.264 Constrained Baseline AVI with row-aligned CAVLC slices and a 50/267-second frame interval. Tests use two physical P cores of an Intel Core i5-12450H under Linux x64. Mediana uses .NET 11 Release Native AOT. FFmpeg 6.1.1 uses two decoder threads on the same cores.

The decoder reads short CAVLC codes directly from ranges of the NAL unit that have been checked for emulation prevention. It reuses the coefficient, zero-count and run tables. The 4×4 inverse transform reuses vector loads for coefficient range checks and scan reordering, and precomputes the default quantizer scales.

## First 33 frames

The API interval starts before `OpenVideoAsync` and ends after the 33rd `ReadFrameAsync`. The process interval includes startup and disposal. Timed runs discard the decoded pixels. Each Mediana result is a median of five fresh processes. FFmpeg is measured over three fresh processes in the same alternating series.

| Decoder | API interval (s) | Process elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | ---: | ---: | ---: | ---: |
| Mediana before (`eaca07a5`) | 3.180 | 3.330 | 5.913 | 268 |
| Mediana after | 2.960 | 2.975 | 5.399 | 303 |
| FFmpeg |  | 2.703 | 4.997 | 324 |

The updated API interval ranges from 2.881 to 2.990 s. All 33 decoded frame SHA-256 hashes match independent FFmpeg output. Mediana returns the original timestamps and frame durations exactly.

A separate process-CPU profile over 132 frames records 18,165 baseline samples and 16,827 updated samples. The direct level reader and run placement account for 22.1% and 17.1% of the updated samples. Their checked counterparts account for 4.3% combined.

## Additional CAVLC inputs

| Input | Pixel format | Median CPU before (s) | Median CPU after (s) |
| --- | --- | ---: | ---: |
| 960×540 | yuv420p | 0.0683 | 0.0677 |
| 1920×1080 | yuv420p | 0.2088 | 0.2125 |
| 1280×720 | yuv422p | 0.1719 | 0.1658 |
| 1280×720 | yuv420p10le | 0.2471 | 0.2424 |

Five runs per input and build decode 33 frames. A separate output check matches those frames against FFmpeg for every input. The raw results include three runs per build of a second 720p High 10 input decoded for 360 frames.

## Sequential MPEG-TS output

Three trials each encode the first 99 frames of the supplied AVI through one decode session. The rendition is 1080×720 H.264 CABAC at QP 26. Each segment contains 33 frames and covers 6.180 s. Time for each segment ends when the next segment opens or final output completes.

| Segment | Elapsed median (s) | Elapsed maximum (s) |
| --- | ---: | ---: |
| 0 | 4.288 | 4.788 |
| 1 | 4.058 | 4.934 |
| 2 | 3.725 | 3.944 |

FFmpeg independently decodes all nine segments. The segment bytes match the earlier build. Every segment begins with a keyframe and keeps all source presentation instants after the one-second MPEG-TS offset, with at most half a 90 kHz tick of rounding.

[Reproduction commands](../2026-12-05-avi-3s/README.md) · [Individual timings and output checks](measurements.json)

## In-place coefficient expansion

The direct CAVLC reader stores short levels in the destination coefficient block.
The run-placement step loads the levels before widening them into their final
positions. It uses SSSE3 for permutation and AVX2 for widening when available.
The direct path and the checked reader produce the same coefficient and bit positions.

These runs compare the 0.1.81 source with in-place expansion using .NET 11
Release Native AOT on the same two physical P-cores. Each row reports the median
of seven fresh processes per build with alternating build order. The four smaller
inputs are four-second FFmpeg/libx264 test patterns encoded at 30 fps with CAVLC,
four slices per picture, GOP 60 and CRF 18.

| Input | Frames | Wall (ms), before → after | CPU (ms), before → after | Peak RSS (MiB), before → after |
| --- | ---: | ---: | ---: | ---: |
| 5472×3648, 4:2:0 8-bit | 33 | 3055 → 2953 | 5719 → 5362 | 270.4 → 261.8 |
| 1920×1080, 4:2:0 8-bit | 120 | 550 → 521 | 696 → 690 | 43.0 → 42.8 |
| 1280×720, 4:2:2 8-bit | 120 | 357 → 381 | 442 → 450 | 48.1 → 40.1 |
| 1280×720, 4:2:0 10-bit | 120 | 556 → 556 | 655 → 628 | 58.9 → 60.4 |
| 960×540, 4:2:0 8-bit | 120 | 324 → 270 | 293 → 282 | 28.0 → 26.8 |

All 513 decoded frame hashes match FFmpeg. All frame timestamps and durations
match 0.1.81 exactly. The same output checks pass with AVX2 disabled.
The first three 1080×720 indexed MPEG-TS segments of the large AVI match 0.1.81
byte for byte at QP 31 CABAC and contain 33, 32 and 32 independently decodable frames.

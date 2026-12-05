# Grouped H.264 CAVLC run placement

The input is a 5472×3648 progressive H.264 Constrained Baseline AVI with 20 row-aligned CAVLC slices per picture and a 50/267-second frame interval. Mediana uses .NET 11 Release Native AOT on two physical P cores of an Intel Core i5-12450H under Linux x64. FFmpeg 6.1.1 uses two decoder threads on the same cores.

## First 33 frames

Mediana's API interval starts before `OpenVideoAsync` and ends after the 33rd `ReadFrameAsync`. The elapsed process interval includes startup and disposal. Timed runs discard the frames. Results are medians from five fresh processes per Mediana build and three for FFmpeg, in alternating order.

| Decoder | API interval (s) | Process elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | ---: | ---: | ---: | ---: |
| Mediana before (`edbe1edd`) | 3.360 | 3.378 | 6.132 | 269 |
| Mediana after | 3.186 | 3.202 | 5.812 | 299 |
| FFmpeg | | 2.722 | 4.948 | 324 |

Updated API timings range from 3.172 to 3.447 s. All 33 frame SHA-256 hashes match FFmpeg. Mediana returns the exact source timestamps and frame durations.

In 6,152 native CPU samples, level decoding accounts for 25.8% and `H264Cavlc.Read` for 25.4%. The grouped run lookup assembles coefficient positions from several `run_before` codes at once. SSSE3 shuffles then place the levels and zeros into the output block. The single-zero case determines its position by counting consecutive one-bit codes.

Additional AVI clips at 960×540 and 1920×1080 in 4:2:0 and 1280×720 in 4:2:2 each match 33 independent FFmpeg frame hashes. Their five-run median CPU times change by +0.2%, −2.3% and −4.1%, respectively.

## Three consecutive MPEG-TS segments

One decode session supplies 99 frames to `HlsRenditionEncoder`. The output is 1080×720 H.264 CABAC at QP 26. Each segment represents 6.180 s and contains 33 frames. Segment time is measured until the next segment opens or the final output closes. The first interval includes opening the AVI.

| Segment | Initial elapsed (s) | Repeated elapsed median (s) | Repeated elapsed maximum (s) |
| --- | ---: | ---: | ---: |
| 0 | 4.536 | 4.360 | 4.379 |
| 1 | 8.634 | 4.242 | 5.140 |
| 2 | 8.167 | 3.918 | 5.307 |

All four packages match the bytes of the earlier build. FFmpeg independently decodes each segment from all three repeated runs. Each begins with a keyframe. The timestamps cover all 99 source instants with the MPEG-TS writer's one-second offset and at most half a 90 kHz tick of rounding.

[Reproduction commands](../2026-12-05-avi-3s/README.md) · [Individual timings and output checks](measurements.json)

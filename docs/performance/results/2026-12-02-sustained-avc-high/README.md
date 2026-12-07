# Sustained High-profile AVC transcode with adaptive B pictures

The two encoders process the entire 43,201-picture, 720p24 video-only source
and write MPEG-TS. Three fresh-process pairs use physical P cores 0 and 6.
Mediana uses Fast CABAC, base QP25, adaptive B luma and B-picture offset +5.
FFmpeg libx264 uses High Profile, `veryfast`, two threads and CRF18.58.
Each encoder uses its own rate settings. Both outputs are decoded and scored
against the same source. Values in the first table are medians.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, High adaptive B pictures | 408.35 | 749.17 | 165.47 | 877,128,852 | 45.309214 | 0.988208 |
| FFmpeg/libx264 veryfast, High | 348.01 | 581.14 | 171.71 | 656,588,308 | 45.270483 | 0.990636 |

Mediana changes elapsed time by +17.3%, CPU by
+28.9%, peak RSS by -3.6% and
MPEG-TS size by +33.6% relative to libx264.
PSNR differs by 0.039 dB and SSIM by 0.00243.

| Pair | Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Other CPU on measured cores (s) |
| --- | --- | ---: | ---: | ---: | ---: |
| 1 | Mediana, High adaptive B pictures | 394.09 | 749.17 | 151.12 | 10.56 |
| 1 | FFmpeg/libx264 veryfast, High | 378.16 | 630.19 | 171.71 | 52.22 |
| 2 | Mediana, High adaptive B pictures | 408.35 | 740.13 | 166.88 | 16.33 |
| 2 | FFmpeg/libx264 veryfast, High | 348.01 | 581.14 | 174.38 | 24.04 |
| 3 | FFmpeg/libx264 veryfast, High | 337.61 | 568.81 | 170.16 | 18.09 |
| 3 | Mediana, High adaptive B pictures | 430.92 | 771.90 | 165.47 | 23.93 |

Every repeat reproduces the complete SHA-256 for its independently decoded
output, all frames and increasing DTS. Maximum normalized source PTS
deviation is 1/180,000 s for Mediana and 1/800 s for FFmpeg.

[Configuration](metadata.json) · [All timings](measurements.jsonl) ·
[Decoded output and clocks](validation.jsonl) ·
[Source decoding profiles](../2026-12-02-h264-source-decoding/README.md) ·
[Before and after for B-picture transforms](../2026-12-01-sustained-avc/b-picture-transforms-and-quantization.md#adaptive-b-transform-at-b-offset-5)

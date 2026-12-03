# H.264 B-picture prediction costs

Fast CABAC B pictures account for the estimated motion-vector syntax when
choosing between direct and single-list predictions. The encoder reuses the
winning vector difference when writing the syntax.

The size estimates interpolate the QP24–26 curves at the respective QP25
control's decoded PSNR and SSIM, independently. Every tested operating point
decodes with FFmpeg and has increasing DTS and matching presentation clocks.
The production candidate reproduces all five QP25 fingerprints.

| Transcode | Size at the same PSNR | Size at the same SSIM |
| --- | ---: | ---: |
| Film | -1.71% | -1.85% |
| Scene join | -1.33% | -1.79% |
| Portrait | -1.74% | -2.33% |
| Synthetic 1080p | -0.20% | -0.05% |
| 180-second chapter | -1.35% | -1.54% |

Six-second HLS timings use both Native AOT binaries on E cores 8 and 9.
The table reports medians of three fresh processes per arm. Quality columns
are changes on the first segment. FFmpeg independently decodes all 13
segments per arm. AAC payloads and audio and video clocks match, and 12
out-of-order requests reproduce the expected fragments.

| Output | Elapsed (s), before / priced | CPU (s), before / priced | Peak RSS (MiB), before / priced | Bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Film 1280×720 | 1.58 / 1.70 | 2.96 / 3.02 | 115.50 / 115.38 | -1.17% | +0.016 | +0.000062 |
| Film 960×540 | 1.33 / 1.31 | 2.42 / 2.42 | 90.62 / 90.62 | -1.14% | +0.001 | +0.000025 |
| Synthetic 1920×1080 | 2.62 / 2.61 | 4.72 / 4.69 | 171.00 / 181.50 | -0.24% | -0.005 | -0.000011 |
| Portrait 1080×1920 | 6.59 / 6.27 | 12.28 / 12.32 | 213.00 / 213.38 | -2.34% | -0.013 | -0.000005 |
| Portrait 540×960 | 4.25 / 4.22 | 8.02 / 8.05 | 133.12 / 135.12 | -2.45% | -0.022 | -0.000008 |

Across two full-length pairs using the prior combined encoder and decoder,
MPEG-TS size decreases from 877,128,852 to 862,536,856 bytes. PSNR changes
from 45.309214 to 45.302062 dB and SSIM from .988208 to .988237. CPU and
elapsed differences reverse between runs.

The Release H.264 and HLS suite passes 1,671 checks. A further 94 checks
pass with hardware intrinsics disabled.

[Configuration](metadata.json) · [Quality curves](quality-curves.jsonl) ·
[Timings](measurements.jsonl) · [Decoded output](validation.jsonl) ·
[HLS fragment playback](hls-validation.jsonl) ·
[Full-length comparison](../2026-12-02-h264-picture-budgets/b-rate-full.jsonl)

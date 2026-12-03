# H.264 CAVLC macroblock reconstruction

Progressive 8-bit 4:2:0 CAVLC decoding reuses plane and block-count
access within a macroblock and can reconstruct two adjacent inter blocks
together with AVX2. The independently linked Native AOT executables use
the same CABAC implementation to isolate the decoder. Each median combines
three rotated fresh processes on physical P cores 2 and 4. The film,
chapter and scene join use CAVLC. The portrait and synthetic sources use
CABAC and exercise the same source-decoding path in both builds.

Every decoded frame matches FFmpeg. Complete transcodes use Fast CABAC QP25
with High adaptive B pictures and a B quantizer offset of +5. All MPEG-TS
outputs reproduce independently scored bytes and clocks. Every HLS playlist
and all 13 initialization-plus-fragment payloads match. FFmpeg independently
decodes both tracks where present, and 12 out-of-order requests reproduce
their payloads and clocks.

| Workload | Elapsed (s), before / local | CPU (s), before / local | Peak RSS (MiB), before / local |
| --- | ---: | ---: | ---: |
| Film, decode | 3.05 / 2.67 | 3.09 / 2.72 | 36.62 / 37.00 |
| Film, transcode | 6.33 / 6.63 | 11.46 / 11.09 | 128.12 / 124.25 |
| 180-second chapter, decode | 23.75 / 20.67 | 23.89 / 20.90 | 40.25 / 40.25 |
| 180-second chapter, transcode | 45.65 / 41.25 | 80.75 / 74.05 | 139.75 / 146.00 |
| Scene join, decode | 4.19 / 3.51 | 4.09 / 3.54 | 36.50 / 37.00 |
| Scene join, transcode | 9.17 / 7.05 | 12.13 / 12.12 | 125.38 / 128.25 |
| Portrait, decode | 4.00 / 4.01 | 4.01 / 3.96 | 47.50 / 47.50 |
| Portrait, transcode | 5.29 / 5.29 | 8.43 / 8.63 | 156.38 / 151.50 |
| Synthetic 1080p, decode | 5.31 / 4.08 | 3.60 / 3.56 | 48.12 / 49.88 |
| Synthetic 1080p, transcode | 7.66 / 8.04 | 9.33 / 9.34 | 235.12 / 232.25 |
| Film HLS 1280×720 | 1.28 / 1.28 | 2.17 / 2.20 | 115.00 / 116.75 |
| Film HLS 960×540 | 1.18 / 0.96 | 1.79 / 1.66 | 90.62 / 90.00 |
| Synthetic HLS 1920×1080 | 2.30 / 2.15 | 3.91 / 3.80 | 226.25 / 193.25 |
| Portrait HLS 1080×1920 | 4.84 / 4.88 | 8.94 / 9.16 | 210.75 / 207.50 |
| Portrait HLS 540×960 | 3.44 / 3.40 | 5.86 / 5.95 | 136.88 / 132.62 |

All three CAVLC sources use less CPU for isolated decoding. The chapter
also uses 8.3% less CPU in the complete transcode, with peak RSS increasing
by 6.25 MiB. The two film HLS renditions show a smaller effect. The CABAC
sources quantify variation outside the changed decoding path.

The Release H.264 and HLS suite passes 1,671 checks. A further 101
checks pass with hardware intrinsics disabled.

[Configuration](metadata.json) · [Timings](measurements.jsonl) ·
[Decoded output](validation.jsonl) · [HLS fragment playback](hls-validation.jsonl)

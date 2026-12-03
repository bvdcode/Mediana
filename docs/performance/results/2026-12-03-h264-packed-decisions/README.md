# H.264 packed CABAC arithmetic

The encoder and decoder share the existing packed probability decisions.
The two independent Native AOT executables each run on physical P cores
2 and 4. Complete video transcodes use High adaptive B pictures,
Fast CABAC QP25, a B-picture offset of +5 and three rotated observations
per arm. All 30 outputs reproduce their previously scored MPEG-TS
fingerprints. HLS uses the same encoder configuration and six-second
segments with AAC. Independent playback succeeds for all 13 fragments
in both arms. The playlists, packet clocks and AAC payloads match.
All 12 reordered requests reproduce their expected payload.

| Workload | Elapsed (s), before / packed | CPU (s), before / packed | Peak RSS (MiB), before / packed |
| --- | ---: | ---: | ---: |
| Film transcode | 6.52 / 5.81 | 10.98 / 10.46 | 127.25 / 133.12 |
| Scene-join transcode | 11.83 / 13.15 | 14.38 / 18.44 | 131.50 / 127.25 |
| Portrait transcode | 5.20 / 5.06 | 8.59 / 8.42 | 155.88 / 147.88 |
| Synthetic transcode | 7.94 / 8.04 | 9.41 / 8.85 | 238.50 / 231.75 |
| 180-second chapter transcode | 45.64 / 41.07 | 78.84 / 71.90 | 142.00 / 138.38 |
| Film HLS 720p | 1.22 / 1.38 | 2.18 / 2.09 | 115.00 / 115.12 |
| Film HLS 540p | 1.16 / 0.95 | 1.76 / 1.70 | 90.88 / 90.50 |
| Synthetic HLS 1080p | 2.16 / 1.90 | 3.45 / 3.45 | 233.75 / 206.62 |
| Portrait HLS 1080 × 1920 | 4.81 / 5.07 | 9.20 / 9.12 | 209.50 / 205.62 |
| Portrait HLS 540 × 960 | 2.99 / 3.08 | 5.73 / 5.74 | 129.75 / 132.62 |


The three-minute source reduces median CPU from 78.84 to 71.90 s.
One rotation on that source increases CPU from 100.59 to 105.43 s.
The scene-join run has 10.93 and 11.59 s of median other CPU activity
on the pinned cores, and the two variants vary substantially across its
three rotations. On E cores 10 and 11 the same-executable experiment
reduces its median CPU from 17.05 to 16.49 s.

The Release H.264 and HLS suite passes 1,671 checks. A further 162
checks pass with hardware intrinsics disabled.

[Configuration](metadata.json) · [Transcode and HLS timings](measurements.jsonl) ·
[Decoded output](validation.jsonl) · [HLS fragment playback](hls-validation.jsonl) ·
[Arithmetic and same-executable comparison](../2026-12-02-h264-source-decoding/README.md#packed-cabac-encoder-decisions)

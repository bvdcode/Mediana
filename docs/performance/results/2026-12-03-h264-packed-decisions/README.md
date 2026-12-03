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

## Full 30-minute comparison

Two reversed orders use the same 43,201-picture 720p24 source on P cores
0 and 6. The two Mediana executables write the identical 877,128,852-byte
MPEG-TS. Its independent FFmpeg decode gives 45.309214 dB PSNR and .988208
SSIM. The libx264 `veryfast` output at CRF18.58 uses 656,588,308 bytes at
45.270483 dB and .990636 SSIM. All outputs preserve their independently
validated fingerprints, displayed picture counts and packet clocks.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Estimated other CPU (s) |
| --- | ---: | ---: | ---: | ---: |
| Mediana before packing | 450.51 | 799.69 | 165.50 | 40.12 |
| Mediana with packing | 418.98 | 756.24 | 161.81 | 20.66 |
| FFmpeg / libx264 | 363.07 | 604.85 | 172.43 | 29.56 |

The closest Mediana runs by background load take 430.57 and 416.59 s
elapsed, 772.68 and 751.17 CPU s, and 25.29 and 21.36 s of estimated other
CPU activity. The faster packed run in this pair retains the same output.

[Full-length runs](full-transcode.jsonl) · [Independent decoded output](../2026-12-02-sustained-avc-high/validation.jsonl)

[Configuration](metadata.json) · [Transcode and HLS timings](measurements.jsonl) ·
[Decoded output](validation.jsonl) · [HLS fragment playback](hls-validation.jsonl) ·
[Arithmetic and same-executable comparison](../2026-12-02-h264-source-decoding/README.md#packed-cabac-encoder-decisions)

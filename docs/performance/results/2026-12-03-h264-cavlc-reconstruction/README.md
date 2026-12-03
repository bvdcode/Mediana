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

## Decode-only runs on the complete source

Two reversed orders decode all 43,201 displayed pictures of the 30-minute
720p24 source on P cores 2 and 4. The timed processes count the pictures.
Separate hash runs confirm every decoded YUV picture against FFmpeg and
reproduce the same ordered aggregate hash for all three executables.

| Decoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Estimated other CPU (s) |
| --- | ---: | ---: | ---: | ---: |
| Mediana before local reconstruction | 260.10 | 243.21 | 42.06 | 118.33 |
| Mediana with local reconstruction | 237.36 | 207.54 | 40.63 | 125.63 |
| FFmpeg 6.1.1 | 91.59 | 96.65 | 78.41 | 70.38 |

Local reconstruction reduces CPU from 224.10 to 219.68 s in the first
order and from 262.31 to 195.39 s in the second. Background CPU activity
varies from 16.86 to 234.39 s across the Mediana runs, affecting elapsed
time and the size of the observed gain.

[Full-source timings and frame hashes](full-decode.jsonl)

## CPU attribution after both codec changes

Separate 5 ms samples on E cores 10 and 11 cover the same 4,321-picture
chapter with the local CAVLC reconstruction, packed CABAC decisions and
B-picture motion pricing. FFmpeg uses libx264 `veryfast`, CRF19.145 and
two video threads. Both transcodes reproduce their independently validated
transport and clocks. Mediana and FFmpeg score 45.167 and 45.131 dB PSNR,
with SSIM .987727 and .989590 and 91,920,344 and 66,900,552 bytes respectively.

| Sampled CPU scope | Mediana (s) | FFmpeg / libx264 (s) |
| --- | ---: | ---: |
| Decoder-only process | 28.525 | 10.620 |
| CAVLC residual reader in decoder-only process | 6.820 | 3.495 |
| Complete transcode process | 94.750 | 85.255 |
| CABAC residual writer in complete transcode | 10.545 | |
| CABAC macroblock writer in complete transcode | | 6.420 |

The scopes are inclusive. The two CABAC writer rows cover different
amounts of macroblock syntax. Decoder-only media packet reads account for
0.035 s of Mediana's sampled CPU.

[Configuration](metadata.json) · [Timings](measurements.jsonl) ·
[Decoded output](validation.jsonl) · [HLS fragment playback](hls-validation.jsonl) ·
[CPU attribution](cpu-profile.json)

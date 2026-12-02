# Time spent decoding source H.264

Both decoders produce the same YUV samples for every displayed picture in
these two inputs. Timing counts pictures to EOF and excludes writing pixel
files. Three fresh-process runs per mode rotate on physical E cores 8 and 9.
The FFmpeg scalar rows use `-cpuflags 0`.

| Input | Decoder / threads | Elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | --- | ---: | ---: | ---: |
| 720p24 film | Mediana | 4.11 | 4.16 | 36.88 |
| 720p24 film | FFmpeg / 1 | 1.61 | 1.58 | 63.54 |
| 720p24 film | FFmpeg / 2 | 1.13 | 1.71 | 67.10 |
| 720p24 film | FFmpeg scalar / 1 | 2.95 | 2.93 | 63.52 |
| 720p24 film | FFmpeg scalar / 2 | 1.99 | 3.06 | 65.28 |
| 1080p24 synthetic | Mediana | 4.94 | 4.95 | 50.12 |
| 1080p24 synthetic | FFmpeg / 1 | 2.80 | 2.80 | 76.25 |
| 1080p24 synthetic | FFmpeg / 2 | 1.85 | 3.02 | 85.62 |
| 1080p24 synthetic | FFmpeg scalar / 1 | 4.30 | 4.28 | 76.11 |
| 1080p24 synthetic | FFmpeg scalar / 2 | 2.34 | 4.44 | 85.61 |

The 865-picture film uses CAVLC. The 432-picture synthetic input uses CABAC.
On both sources, one-thread FFmpeg with SIMD disabled consumes less CPU than
Mediana with its normal SIMD dispatch. The default SIMD path reduces FFmpeg's
CPU use further.

[Commands and input fingerprints](configuration.json) · [All dispatch runs](dispatch.jsonl)

## Complete 30-minute input

Two pairs on physical P cores 2 and 4 run in opposite orders. The timing
operation reads all 43,201 pictures and counts them to EOF. A separate
comparison computes YUV SHA-256 for every displayed picture in both
decoders. All hashes match in presentation order.

| Decoder | Elapsed median (s) | CPU median (s) | Peak RSS median (MiB) |
| --- | ---: | ---: | ---: |
| Mediana | 236.39 | 230.26 | 39.19 |
| FFmpeg / 2 | 59.96 | 80.02 | 79.66 |

Mediana uses 2.88× the CPU and 49% of the peak memory in this decoder-only
comparison. The complete transcode uses the same input.

[Individual timings and decoded frame verification](whole.json) ·
[Complete transcode comparison](../2026-12-02-sustained-avc-high/README.md)

## CPU samples from a 4,321-picture chapter

GNU gprofng samples each process at 5 ms on the same physical cores.
The libavcodec and libx264 binaries have matching build IDs and executable
segment hashes with and without their debug symbols. The CPU figures below
are samples attributed to the listed scopes. Nested stages can overlap.

| Operation or scope | Mediana CPU (s) | FFmpeg CPU (s) |
| --- | ---: | ---: |
| Whole decoder-only process | 29.195 | 10.555 |
| CAVLC residual reader, decoder-only | 6.280 | 3.465 |
| Whole transcode process | 91.025 | 75.320 |
| Decoder submit / slice decode in the transcode | 23.715 | 8.155 |

The transcode column difference for these decoder scopes is **15.560 CPU s**.
That is close to the **15.705 CPU s** difference between whole processes.
The two scopes enter at different layers. The comparison locates the gap
without requiring the figures to add up across process boundaries.

Disabling SIMD raises FFmpeg decoder-only CPU to 20.255 s. Its per-macroblock
motion compensation rises from 1.855 to 7.355 s and loop filtering from 0.560
to 2.780 s. The CAVLC residual stage remains in the same range at 3.015 s.
FFmpeg keeps neighbouring coefficient counts in a macroblock cache and
selects a specialized reconstruction path for ordinary 8-bit macroblocks.
[FFmpeg CAVLC implementation](https://ffmpeg.org/doxygen/6.1/h264__cavlc_8c_source.html#l00432) ·
[FFmpeg macroblock reconstruction](https://ffmpeg.org/doxygen/6.1/h264__mb_8c_source.html#l00800)

Both transcodes reproduce their independently verified MPEG-TS file hashes
and clocks. Mediana / x264 have PSNR 45.167869 / 45.131381 dB and SSIM
0.987698 / 0.989590. MPEG-TS sizes are 93,189,156 / 66,900,552 bytes.

[Function samples and transcode validation](chapter-profile.json)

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

## Paired inverse transform for CAVLC luma

One .NET 11 Native AOT executable compares three modes on physical P cores
0 and 6. The local-metadata mode binds pixel, coefficient count and mode
spans once per macroblock. The paired mode also uses AVX2 for two adjacent
coded 4×4 luma blocks when their coefficients fit the vector kernel. An
independent scalar comparison covers 26,624 pairs across all 52 QPs.

| Input | Decoder CPU (s), control / local / paired | Transcode CPU (s), control / local / paired |
| --- | ---: | ---: |
| 720p24 film, 865 frames | 2.75 / 2.71 / 2.67 | 9.98 / 9.92 / 9.83 |
| 720p24 chapter, 4,321 frames | 23.99 / 23.36 / 22.80 | 73.35 / 75.01 / 72.28 |
| 720p24 scene join, 913 frames | 4.21 / 3.98 / 4.10 | 12.69 / 12.53 / 12.48 |
| Portrait video, 180 frames | 4.38 / 4.26 / 4.31 | 9.07 / 9.14 / 9.29 |
| 1080p24 synthetic, 432 frames | 3.79 / 3.81 / 3.82 | 10.21 / 10.23 / 10.08 |

Each cell gives three separately timed process medians. The last two inputs
use CABAC and exercise the unchanged dispatch as controls. All source frames
match FFmpeg in display order and every complete TS matches the previously
verified digest. On the chapter, paired reconstruction reduces decoder CPU by
5.0% and full-transcode CPU by 1.5%. Median transcode elapsed is 39.22 / 40.64 /
37.44 s and peak RSS is 141.88 / 138.62 / 142.50 MiB.

[All timings and frame fingerprints](cavlc-luma-pairs.jsonl)

## .NET 11 compilation modes

Release .NET SDK 11.0.100. Both Native AOT builds target x86-64-v3. The
profiled build passes the runtime pack's `StandardOptimizationData.mibc`
to ILC through `IlcMibcPath`. The two managed modes use tiered JIT and
quick JIT for loops, with Dynamic PGO disabled or enabled. Each mode
uses a fresh process on physical P cores 2 and 4. All decoded source
frames and complete TS files match the previously verified digests.

| Input | Default AOT CPU (s) | AOT runtime profile CPU (s) | Tiered JIT CPU (s) | Tiered JIT with PGO CPU (s) |
| --- | ---: | ---: | ---: | ---: |
| Film transcode | 10.48 | 10.60 | 13.36 | 17.05 |
| Chapter transcode | 75.50 | 71.95 | 74.58 | 72.44 |
| Portrait transcode | 8.07 | 8.09 | 11.95 | 14.11 |
| Synthetic transcode | 8.98 | 8.91 | 12.15 | 14.46 |

| Chapter transcode, 4,321 frames | Elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | ---: | ---: | ---: |
| Default AOT | 48.73 | 75.50 | 139.56 |
| AOT with stock runtime profile | 41.31 | 71.95 | 139.56 |
| Tiered JIT | 51.88 | 74.58 | 172.64 |
| Tiered JIT with PGO | 46.25 | 72.44 | 184.77 |

The stock profile increases isolated chapter decoder CPU from 22.01 to
23.61 s. The full transcode uses 4.7% less median CPU in two reversed pairs.
The first baseline run and the first managed run coincide with over 35 CPU
seconds of other activity on the measured cores. The recorded times characterize
this four-source comparison.

[All timings and frame fingerprints](dotnet-codegen-h264.jsonl) ·
[Native AOT profile build integration](https://github.com/dotnet/runtime/blob/main/src/coreclr/nativeaot/BuildIntegration/Microsoft.NETCore.Native.targets)

### Complete 30-minute transcode

Two reversed pairs of the Native AOT builds run on physical P cores 2
and 4. Each run encodes all 43,201 frames with Fast CABAC, QP25, adaptive
B luma and B offset +5. Every transport matches the independently scored
877,128,852-byte output at PSNR 45.309214 dB and SSIM 0.988208. The
dimensions, picture order, clocks and output quality are identical.

| Pair | Native AOT mode | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Other activity on measured cores (CPU s) |
| --- | --- | ---: | ---: | ---: | ---: |
| 1 | Default | 412.45 | 748.63 | 171.00 | 19.82 |
| 1 | Stock runtime profile | 429.56 | 676.02 | 162.75 | 123.78 |
| 2 | Stock runtime profile | 423.24 | 768.87 | 161.88 | 17.78 |
| 2 | Default | 457.82 | 760.21 | 157.88 | 102.52 |

Across both pairs, default/profile medians are 435.14 / 426.40 s elapsed,
754.42 / 722.45 CPU s and 164.44 / 162.31 MiB peak RSS. Timing differences
reverse across pairs. Estimated background activity differs by 85–104
CPU seconds between the two members of each pair. Comparing the two
lowest-contention observations gives +2.6%
elapsed and +2.7% CPU with the stock profile. The default build policy stays.

[Individual full-length measurements](dotnet-aot-full.jsonl) ·
[Independent full output validation](../2026-12-02-sustained-avc-high/validation.jsonl)

### Native AOT CPU attribution

Four separate 5 ms samples use the same 4,321-picture chapter and physical
P cores 2 and 4. Both transcode profiles reproduce the independently checked
transport digest. Scopes below are inclusive. The encoder and decoder
function rows can overlap their descendants.

| Scope | Default AOT CPU (s) | Stock runtime profile CPU (s) |
| --- | ---: | ---: |
| Decoder-only process | 22.225 | 21.800 |
| Decoder-only submit | 17.985 | 18.745 |
| Complete transcode process | 75.855 | 68.125 |
| Decoder submit in transcode | 20.410 | 19.185 |
| Encoder submit in transcode | 43.060 | 39.070 |
| CABAC bin writing in transcode | 7.355 | 6.540 |
| Runtime spin waits in transcode | 0.060 | 0.060 |

The sampled full-transcode reduction is spread across decode and encode.
Runtime spin waits stay at 0.060 s. Estimated other activity on the same
cores is 5.84 / 0.67 CPU s during default/profile transcode sampling.

[Sampled scopes, CPU counters and output hashes](dotnet-aot-stage-profile.json)

### Cold HLS requests

Two x86-64-v3 Native AOT builds run on P cores 0 and 6. Each uses the same
Fast CABAC and audio settings, six-second segments, QP25, temporal
quantization, adaptive B transforms and B offset +5. The table shows
medians of three fresh six-second requests per mode. The playlists and all 13
initialization-plus-fragment payloads match byte for byte. FFmpeg independently
decodes the media and checks both clocks. Two film variants also contain a
short video-only tail. All 12 out-of-order replays reproduce their expected
fragments and clocks.

| Output | Elapsed (s), default / profile | CPU (s), default / profile | Peak RSS (MiB), default / profile |
| --- | ---: | ---: | ---: |
| 720p film | 1.47 / 1.30 | 2.58 / 2.32 | 114.75 / 115.50 |
| 540p film | 0.97 / 0.97 | 1.74 / 1.73 | 90.88 / 90.63 |
| 1080p synthetic | 1.89 / 2.10 | 3.37 / 3.44 | 166.88 / 200.25 |
| 1080×1920 portrait | 5.14 / 5.11 | 9.19 / 9.77 | 216.25 / 210.25 |
| 540×960 portrait | 2.98 / 2.96 | 5.61 / 5.49 | 131.38 / 132.50 |

[Cold timings, complete fragment hashes and clock checks](dotnet-aot-hls.jsonl)

## Local CAVLC intra 4×4 reconstruction

A progressive 8-bit CAVLC trial binds the luma pixels, block counts and
mode spans once per macroblock. It gathers only the neighbours referenced
by the selected intra mode and uses the existing coefficient and inverse
transform implementations. One x86-64-v3 Native AOT build runs both arms on
physical E cores 10 and 11. Each timing cell is the median of three fresh
processes.

| Input | Isolated decode CPU (s), control / trial | Complete transcode CPU (s), control / trial |
| --- | ---: | ---: |
| Film, 865 frames | 4.26 / 3.99 | 15.57 / 15.34 |
| Chapter, 4,321 frames | 32.96 / 31.37 | 104.02 / 100.94 |
| Scene join, 913 frames | 5.70 / 5.55 | 17.52 / 17.83 |
| Portrait, 180 frames | 5.52 / 5.69 | 11.97 / 12.05 |
| Synthetic 1080p, 432 frames | 4.96 / 5.05 | 12.33 / 12.24 |

The last two inputs use CABAC and exercise the existing route in both
arms. Every source picture matches the independent FFmpeg frame hash and
the complete TS reproduces its previous digest. On the chapter, transcode
elapsed time is 54.89 / 51.54 s and peak RSS is 141.38 / 140.00 MiB. This
isolated experiment uses 4.8% less CPU in the chapter decoder and 3.0% less
in the full transcode.

[All timings and source frame fingerprints](cavlc-local-intra4.jsonl)

## CABAC encoder inter luma

This experiment binds the picture plane, nonzero counts and block modes
once per reconstructed inter macroblock. The variant writes nonzero
counts in the existing CABAC order before reconstructing the rows.
A second variant applies the AVX2 inverse transform to adjacent
nonzero 4×4 blocks when the paired kernel can process both.
The disposable B encoder keeps its existing syntax path.

The same Native AOT executable rotates all three modes on physical P
cores 2 and 4. All 45 complete transcodes reproduce the respective
independently decoded transport fingerprints. The table gives medians
from three runs per source and mode.

| Source | Elapsed (s), control / local / paired | CPU (s), control / local / paired | Peak RSS (MiB), control / local / paired |
| --- | ---: | ---: | ---: |
| Film | 6.37 / 6.31 / 6.45 | 11.10 / 11.18 / 11.23 | 126.38 / 126.25 / 122.25 |
| Scene joins | 6.13 / 5.77 / 6.08 | 10.81 / 10.64 / 10.86 | 129.12 / 125.38 / 121.88 |
| Portrait | 5.10 / 9.93 / 5.97 | 8.16 / 7.94 / 7.80 | 155.75 / 157.25 / 161.62 |
| Synthetic | 5.22 / 5.56 / 5.68 | 9.59 / 9.35 / 9.34 | 240.88 / 228.38 / 237.12 |
| Chapter | 44.16 / 37.72 / 43.42 | 79.14 / 65.80 / 77.41 | 141.25 / 140.88 / 145.88 |

Chapter CPU varies considerably between repeats. In the lowest-contention
rotation it takes 64.17, 63.01 and 63.21 CPU seconds,
with estimated background CPU under 0.5 seconds per run.
The local path is faster in all three chapter rotations.
The remaining inputs show smaller or mixed gains.

[Complete timings and matching transport fingerprints](cabac-inter-luma.jsonl)

Four further chapter pairs rotate the existing and local paths on the
same physical cores. They reproduce the same transport hash. Five
independently decoded HLS cases preserve all 13 fragment fingerprints,
the playlists, packet clocks and AAC data. All 12 reordered requests
match. The HLS timings are medians from three cold first-segment runs.

| Workload | Elapsed (s), existing / local | CPU (s), existing / local | Peak RSS (MiB), existing / local |
| --- | ---: | ---: | ---: |
| Chapter repeat | 40.41 / 40.10 | 73.16 / 73.06 | 141.75 / 142.56 |
| Film HLS 720p | 1.43 / 1.27 | 2.42 / 2.23 | 115.50 / 115.88 |
| Film HLS 540p | 1.10 / 1.00 | 1.80 / 1.73 | 90.75 / 90.38 |
| Synthetic HLS 1080p | 2.30 / 2.05 | 3.57 / 3.57 | 200.00 / 207.75 |
| Portrait HLS 1080 × 1920 | 4.71 / 5.00 | 8.95 / 9.09 | 213.38 / 209.88 |
| Portrait HLS 540 × 960 | 3.06 / 3.23 | 5.74 / 5.82 | 131.62 / 131.50 |

The chapter repeat shows nearly equal total CPU. HLS CPU changes depend
on the source and rendition. These results retain the existing inter
luma writer.

[Chapter repeats](cabac-inter-luma-repeat.jsonl) ·
[Cold HLS timings and exact playback validation](cabac-inter-luma-hls.jsonl)

## Packed CABAC encoder decisions

The encoder reads the least-probable interval, both next context states
and the least-probable shift from the decoder's existing 2 KiB decision
table. The comparison uses the same Native AOT binary for the established
writer and the packed writer. Carry handling and output storage are shared.

An interval comparison covers all 128 context states, all 255 normalized
ranges and both bin values. A further 512 arithmetic streams interleave
decisions, bypass words and termination. All 1,113,856 decisions match
the arithmetic state and context, and all 512 NAL units match byte for byte,
in normal JIT, hardware-disabled JIT and x86-64-v3 Native AOT.

All 30 complete transcodes preserve the established transport fingerprints
on E cores 10 and 11. Each median comes from three runs per case and arm.

| Source | Elapsed (s), established / packed | CPU (s), established / packed | Peak RSS (MiB), established / packed |
| --- | ---: | ---: | ---: |
| Film | 9.90 / 9.12 | 16.87 / 15.49 | 124.62 / 127.62 |
| Scene joins | 8.87 / 8.56 | 17.05 / 16.49 | 119.75 / 125.38 |
| Portrait | 6.72 / 6.70 | 12.03 / 11.85 | 145.62 / 149.75 |
| Synthetic | 6.89 / 6.87 | 13.25 / 12.89 | 239.12 / 234.00 |
| Chapter | 51.51 / 49.77 | 101.24 / 97.44 | 143.50 / 141.00 |


[All timings and matching transport fingerprints](cabac-packed-decision.jsonl)

## Local CAVLC macroblock reconstruction

Four modes share one Native AOT executable on E cores 8 and 9.
Local luma binds plane and neighbour state for intra 4×4 prediction
and pairs adjacent inter 4×4 inverse transforms when both blocks are
coded. Local chroma binds both 4:2:0 planes and reuses the constant
reconstruction for blocks with only DC coefficients. The combined mode
runs both paths. CABAC inputs exercise the ordinary decoder.

The five source validations compare every displayed YUV frame with a
separate FFmpeg decode. All 60 complete Fast CABAC transcodes reproduce
their respective independently scored transport hashes. Each median
uses three runs. The full elapsed, CPU and peak RSS values are in the
measurement records.

| Source | Standalone decode CPU (s), control / luma / chroma / both | Full transcode CPU (s), control / luma / chroma / both |
| --- | ---: | ---: |
| Film | 4.22 / 3.81 / 4.11 / 3.64 | 15.96 / 15.20 / 15.52 / 14.97 |
| Scene joins | 5.47 / 5.04 / 5.28 / 4.73 | 16.17 / 15.07 / 15.89 / 15.76 |
| Portrait | 5.49 / 5.75 / 5.53 / 5.52 | 11.99 / 11.86 / 11.70 / 11.83 |
| Synthetic | 5.27 / 5.06 / 5.11 / 5.18 | 13.17 / 13.72 / 13.89 / 13.00 |
| Chapter | 30.57 / 26.86 / 28.00 / 25.22 | 101.47 / 96.37 / 98.79 / 96.15 |


[Timings and exact source and output fingerprints](cavlc-macroblock.jsonl)

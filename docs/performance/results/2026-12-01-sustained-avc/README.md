# Sustained H.264 transcoding

December 1–2, 2026 · Intel Core i5-12450H · Ubuntu 24.04 x64 · Mediana Release
Native AOT with .NET 11.0.100 · FFmpeg 6.1.1 with libx264 `veryfast`.

The input is the 30-minute 1280×720 AVC source at approximately 24 fps. Both
programs encode video only, use two-second GOPs, write MPEG-TS to tmpfs and
process all 43,201 pictures. The [input preparation](../2026-11-06-expanded/README.md#inputs-and-preparation)
and [source attribution](../../../real-hd.md) describe the source. Its full
SHA-256 is in the measurement metadata.

## Decode to end of stream

The decoder reads the first video track, counts each frame and releases its
media buffer. Neither measurement hashes or writes the pixels. The recorded
Mediana executable writes one small clock header. Both engines use access to
P cores 0 and 6, with FFmpeg configured for two video decoder threads.

Values are **Mediana / FFmpeg** and show medians from two fresh-process pairs
in reverse order. The Mediana build predates grouped CAVLC skip reconstruction.

| Frames | Elapsed (s) | CPU (s) | Peak RSS (MiB) |
| ---: | ---: | ---: | ---: |
| 865 | 4.075 / 1.055 | 4.100 / 1.370 | 42.31 / 65.55 |
| 43,201 | 322.005 / 76.405 | 315.060 / 103.100 | 49.25 / 78.60 |

Both engines read the complete video stream in each run. Mediana reports zero
retained media bytes after disposal. [Timings and settings](decode-count-only.json).
[Frame hash measurements](../2026-12-01-refresh/README.md) include a separate
full-size YUV comparison.

## Paired runs

Values are **Mediana / FFmpeg**. Each metric is the median of the
complete pairs in its row. Both engines in each pair use the same two
physical P cores.

| Configuration | Pairs | Logical CPUs | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes |
| --- | ---: | --- | ---: | ---: | ---: | ---: |
| Baseline/CAVLC, serial | 1 | 2, 4 | 1,059.499 / 357.022 | 999.791 / 540.943 | 72.38 / 139.27 | 2,319,701,168 / 2,276,207,932 |
| Baseline/CAVLC, buffered | 3 | 2, 4 | 793.794 / 291.447 | 1,023.310 / 497.788 | 66.50 / 138.73 | 2,319,701,168 / 2,276,265,272 |
| Baseline/CAVLC, buffered with spatial P-macroblock analysis | 3 | 2, 4 | 670.304 / 275.554 | 879.486 / 472.584 | 55.00 / 139.36 | 2,319,337,388 / 2,276,145,516 |
| Baseline/CAVLC, buffered with integer motion refinement limits | 3 | 2, 4 | 613.227 / 312.746 | 810.460 / 505.480 | 55.50 / 138.61 | 2,319,424,996 / 2,276,162,812 |
| Fast CABAC, buffered | 1 | 0, 6 | 641.490 / 326.574 | 891.382 / 571.638 | 69.38 / 170.95 | 907,384,256 / 674,805,884 |
| Fast CABAC, independent GOPs | 3 | 0, 6 | 519.162 / 348.735 | 984.590 / 584.799 | 165.18 / 173.59 | 907,384,256 / 674,805,884 |
| Fast CABAC, independent GOPs at `8b9e1775` | 1 | 0, 6 | 517.990 / 408.356 | 973.824 / 678.914 | 165.75 / 172.44 | 907,384,256 / 674,805,884 |

The Mediana serial and original buffered Baseline/CAVLC outputs are
byte-identical. The original buffered median
is 25.1% below the serial elapsed observation. Buffered elapsed time ranged
from 707.358 to 825.148 s for Mediana and 267.407 to 330.048 s for FFmpeg.
Both Baseline encoders target 10 Mbit/s and use a two-second rate-control
buffer. The spatial mode analysis compares an Intra16 predictor with
motion-compensated prediction within P pictures. Across three full runs,
Mediana elapsed time is 15.6% below the original buffered median and CPU time
is 14.1% lower. Transport size changes by less than 0.02%, and the output gains
1.83 dB of PSNR. Compared with libx264 in the same pairs, the spatial encoder
uses 2.43× elapsed time and 1.86× CPU time. Its transport size is about 1.9%
larger and PSNR is 1.72 dB lower. Elapsed time ranged from 664.231 to
724.689 s for Mediana and 262.522 to 321.149 s for FFmpeg.

The integer-motion refinement limit keeps full luma and chroma scoring and
skips the fractional-neighborhood search for low-error blocks. In the before/after run
on cores 2 and 4, elapsed time changes from 637.949
to 601.356 s (5.7% lower), and CPU from
845.480 to 795.400 s (5.9% lower).
PSNR changes by -0.077 dB and MPEG-TS size by +0.0038%.
Against the same 260.763-second FFmpeg run, the elapsed
ratio changes from 2.45× to 2.31×. Host activity on
the pinned cores varied across the runs. The table gives all three paired
medians. The measured streams have comparable MPEG-TS size, with a
1.80 dB PSNR lead for libx264.

The Fast CABAC arms use Mediana QP26 with temporal quantization and x264
CRF18.45. The independent GOP arm allows up to 40 queued or encoder-held input
frames. Both programs reproduce their buffered-arm output SHA-256 values.
Mediana elapsed time ranges from 466.925 to 528.951 s and FFmpeg from 340.350
to 358.780 s. Against the single buffered observation, the independent GOP
median uses 19.1% less elapsed time, 10.5% more CPU and 95.80 MiB more peak
memory. The first independent GOP observation uses 27.2% less elapsed time
and 0.5% more CPU than the buffered observation.

At the observed medians, independent GOP encoding uses 1.49× the elapsed
time and 1.68× the CPU time of its reference. It produces 34.5% more
MPEG-TS bytes at near-equal PSNR.

The repeat at `8b9e1775` uses 1.27× the elapsed time and 1.43× the CPU
time of its paired FFmpeg run. Mediana elapsed time is within 0.3% of its
earlier median, and FFmpeg elapsed time is 17.1% higher than its earlier
median. Both transports reproduce their earlier SHA-256 values. Full
decode checks all 43,201 pictures with PSNR of 45.404 / 45.403 dB and
SSIM of 0.987800 / 0.990958. Both streams have strictly increasing DTS.
[Repeat measurements and validation](current-fast-cabac.json).

## Single B-picture experiment

One complete three-arm comparison on P cores 0 and 6 uses the same
30-minute input and a 40-frame independent group queue. The experimental
encoder uses one non-reference B picture between P anchors and temporal
direct prediction. Its base QP is 25 with temporal quantization on the
anchors and QP28 for B pictures. The P-only control uses temporal QP26.
FFmpeg uses libx264 `veryfast` with CRF18.45.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, P only | 496.654 | 927.280 | 163.91 | 907,384,256 | 45.404394 | 0.987800 |
| Mediana, experimental B pictures | 455.116 | 835.808 | 171.75 | 932,066,964 | 45.486004 | 0.988205 |
| FFmpeg/libx264 veryfast | 349.233 | 577.070 | 171.71 | 674,805,884 | 45.403264 | 0.990958 |

The B-picture experiment uses 8.4% less elapsed time and 9.9% less CPU
time than the P-only control, with 2.7% more MPEG-TS bytes and 0.082 dB
higher PSNR. At a similar PSNR to libx264, it uses 1.30× the elapsed time,
1.45× the CPU time and 1.38× the transport bytes. Independent decode checks
all 43,201 pictures for each arm. Both Mediana streams start at one second,
have strictly increasing DTS and reproduce the source-relative presentation
timeline to within 1/180000 s. [Measurements and validation](single-b-picture.json).

A separate run on the same cores increases the B-picture quantizer to 29.
It uses 430.837 s elapsed, 807.441 CPU s and 166.00 MiB peak RSS.
The 906,216,212-byte transport is within 0.13% of the P-only size.
The decoded PSNR is 45.295282 dB and SSIM is 0.987919. All 43,201
pictures and source-relative clocks pass the same validation.

### B-picture encoding through the library

The Native AOT benchmark uses the library option through
`h264-fast-cabac-transcode {input} {output} 25 groups 40 --b-pictures`.
It uses the same P cores, input, temporal quantization and output storage.
The library's B-picture quantizer offset is 4 and its decode lead is 100 ms.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, B pictures at QP29 | 887.920 | 784.160 | 163.75 | 906,216,212 | 45.295282 | 0.987919 |

The library output reproduces the calibrated experiment's file size,
PSNR, SSIM and source-relative presentation clocks. All 43,201 pictures
decode independently with strictly increasing DTS. Against the previously
measured P-only control above, CPU time is 15.4% lower and transport
size is 0.13% smaller. Background CPU activity was high during this
separate observation. Its elapsed time has no paired control in that
workload period. [Measurement and output checks](bidirectional-product.json).

### Current build on the same cores

One observation per mode on physical P cores 0 and 6 uses the same Native
AOT executable for the P-only mode at base QP26 and the B-picture mode
at base QP25 with an offset of 4 on B pictures. FFmpeg runs between the
two Mediana modes with two decoder and encoder threads and CRF18.45. The
complete input, GOP interval and tmpfs output storage are shared.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, P only | 479.540 | 891.15 | 172.25 | 907,384,256 | 45.404394 | 0.987800 |
| Mediana, B pictures | 411.870 | 770.17 | 170.75 | 906,216,212 | 45.295282 | 0.987919 |
| FFmpeg/libx264 veryfast | 326.330 | 550.20 | 172.03 | 674,805,884 | 45.403264 | 0.990958 |

The B-picture mode reduces elapsed time by 14.1% and CPU time by 13.6%.
Against FFmpeg, it takes 26.2% longer and uses 40.0% more CPU with peak RSS
within 1.3 MiB. Its transport is 34.3% larger, PSNR is 0.108 dB lower and
SSIM is 0.0030 lower. Estimated other work on the pinned cores accounts
for 25.61, 19.28 and 41.91 CPU seconds in table order.

Full independent decoding of the B-picture output verifies all 43,201
frames, strictly increasing DTS and source-relative PTS within
1/180,000 s. The P-only and FFmpeg outputs match their previously
decoded transports byte for byte. [Timings, commands and output checks](bidirectional-current.json).

### Adaptive transform observation

One fresh-process run per mode on P cores 0 and 6 uses an experimental
Native AOT build with the same B-picture luma selection as the library
option. Mediana uses base QP25 and temporal quantization. Both Mediana
modes use the same build and the same video-only 43,201-frame input.
FFmpeg uses the settings in the previous comparison.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM | Other CPU (s) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, B pictures with 4×4 luma | 461.02 | 878.31 | 187.25 | 906,216,212 | 45.295282 | 0.987919 | 27.73 |
| Mediana, adaptive B-picture luma | 536.26 | 991.01 | 172.00 | 892,484,692 | 45.356625 | 0.988095 | 54.39 |
| FFmpeg/libx264 veryfast | 444.14 | 714.56 | 174.92 | 674,805,884 | 45.403264 | 0.990958 | 109.71 |

The adaptive B-picture arm reduces MPEG-TS size by 1.52% and increases
PSNR by 0.061 dB. It uses 12.83% more CPU and 16.32% more elapsed
time in this observation. Peak RSS decreases by 15.25 MiB.

FFmpeg independently decodes the full adaptive output. It contains
43,201 frames, with increasing DTS and source-relative PTS within
1/180,000 s. The two other transports reproduce their independently
verified fingerprints. The two short HLS measurements use the
[library option](../2026-12-02-h264-adaptive-b/README.md).

[Timings, settings and decoded results](bidirectional-adaptive.json).

### Adaptive B transform at B offset +5

Two fresh-process pairs use one Native AOT executable at base QP25 and a
B-picture QP offset of +5 on physical P cores 0 and 6.
Each processes all 43,201 source pictures. The second pair reverses the order.

| Execution order | Mode | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM | Other CPU (s) |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Adaptive first | High adaptive B pictures | 394.09 | 749.17 | 151.12 | 877,128,852 | 45.309214 | 0.988208 | 10.56 |
| Adaptive first | Main 4×4 B pictures | 450.02 | 847.67 | 161.88 | 889,318,020 | 45.286854 | 0.988203 | 28.05 |
| Main first | Main 4×4 B pictures | 392.35 | 724.63 | 162.88 | 889,318,020 | 45.286854 | 0.988203 | 10.28 |
| Main first | High adaptive B pictures | 408.35 | 740.13 | 166.88 | 877,128,852 | 45.309214 | 0.988208 | 16.33 |

Adaptive B produces 1.37% fewer transport bytes and PSNR is 0.022 dB higher
with nearly identical SSIM. CPU changes by −11.62% in the first pair and
+2.14% in the reversed pair. Elapsed changes by −12.43% and +4.08%.
Pinned-core background activity also varies.
FFmpeg independently decodes every adaptive picture with strictly increasing
DTS and source-relative PTS within 1/180,000 s. Both repeat transports
reproduce the independently verified SHA-256 values from the first pair.

[Full timings and output checks](adaptive-b-offset-full.json) ·
[Excerpt size–quality curves](adaptive-b-offset-excerpts.json)

### High-profile comparison with libx264 veryfast

FFmpeg/libx264 uses High Profile, CRF18.58 and two threads. Both processes
use the same complete input and P cores 0 and 6. The libx264 observation
follows the Main/adaptive Mediana comparison. Timing includes decoding,
encoding and MPEG-TS writing in each process.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, High adaptive B pictures | 394.09 | 749.17 | 151.12 | 877,128,852 | 45.309214 | 0.988208 |
| FFmpeg/libx264 veryfast, High | 378.16 | 630.19 | 171.71 | 656,588,308 | 45.270483 | 0.990636 |

Mediana changes elapsed time by +4.2%, CPU time by
+18.9%, peak RSS by -12.0% and transport size
by +33.6% in these individual observations.
Estimated other CPU work on the pinned cores is 10.56
seconds during Mediana and 52.22 during FFmpeg.
Independent decoding verifies all 43,201 pictures for both encoders
with strictly increasing DTS.

[Full libx264 timing and validation](adaptive-b-x264-high.json) ·
[Three verified pairs](../2026-12-02-sustained-avc-high/README.md) ·
[Cold HLS requests at 720p and 540p](../2026-12-02-h264-adaptive-b-offset/README.md)

### Anchor quantization at matched PSNR and SSIM

All 41 fresh-process observations use the same Native AOT executable on
physical P cores 2 and 4. B pictures keep offset +5. The middle column
disables only macroblock-level quantizer offsets on the anchors, preserving
the keyframe QP adjustment. The last column combines the temporal offsets
with a mean-centered adjustment from reduced-luma activity.

| Source | Size with uniform anchor QP | Size with temporal offsets plus activity |
| --- | ---: | ---: |
| 720p film | +15.66% | -0.71% |
| 720p source join | +1.38% | +3.33% |
| 1080×1920 phone | +0.61% | +0.79% |
| 1080p synthetic | -0.94% | -3.20% |

Each value compares against the existing temporal offsets at base QP25.
Size estimates use logarithmic interpolation within the observed PSNR
and SSIM curves and take the larger of the two estimates. The uniform
arm needs a finer base QP to reach the control quality on the film and
source join. The activity adjustment changes size in both directions
across the sources. FFmpeg verifies every output and its clocks.

[Quality points, CPU, memory and matched-size estimates](anchor-quantizer-allocation-excerpts.jsonl)

### Smoother temporal quantizer range

All 36 points use adaptive B luma, B-picture offset +5 and the same
Native AOT build on physical P cores 2 and 4. The smooth curves keep the
current lookahead and prediction cost. They adjust QP one step at a time
and allow larger reductions on highly reused blocks. The reference
point is the existing allocation at QP25.

| Source | Size with smooth offsets up to 8 QP | Size with smooth offsets up to 12 QP |
| --- | ---: | ---: |
| 720p film | +0.29% | +0.29% |
| 720p source join | +1.93% | +1.93% |
| 1080×1920 phone | +1.76% | +1.76% |
| 1080p synthetic | +1.22% | +1.22% |

Size is estimated at the larger of the sizes required to match each
of PSNR and SSIM. The wider curves increase size on all four sources.
FFmpeg independently decodes all outputs and verifies their clocks.

[Quality points and matched-size estimates](anchor-quantizer-range-excerpts.jsonl)

### Reference quantizer map at equal picture roles

A 720p24 film has 19 I, 432 P and 414 disposable B pictures. x264 uses
one B picture, no B-pyramid and a fixed 48-picture keyframe interval.
The x264 stats pass reproduces its regular coded slice bytes. The shared
picture structure permits applying its measured anchor offsets to the
Mediana encoder as a comparison of quantizer allocation. Seven complete
outputs independently decode with exact normalized presentation clocks.

| Matching metric | Ordinary Mediana | Reference offsets in Mediana | Estimated size change |
| --- | ---: | ---: | ---: |
| PSNR 46.703695 dB | 12,878,188 bytes | 12,983,840 bytes | +0.82% |
| SSIM 0.990202 | 12,878,188 bytes | 11,822,643 bytes | -8.20% |

At the observed QP25 point, reference offsets produce 12,710,116 bytes,
46.574750 dB and 0.991110 SSIM. These curves show the quality trade-off
for this film. Matching both metrics in this comparison requires the
larger size in the PSNR row.

[Picture roles, independent output checks and measured curves](anchor-external-map-film.jsonl)

### Reference quantizer map at fixed B QP

Three inputs retain the same displayed I/P/B roles across the reference and
Mediana. The reference offsets modify only the anchor pictures. Every
Mediana curve uses absolute QP30 on the disposable B pictures. The table
compares estimated MPEG-TS size with the ordinary Mediana QP25 point.

| Source | Size at equal PSNR | Size at equal SSIM |
| --- | ---: | ---: |
| 720p24 film | +0.94% | -8.26% |
| 1080×1920 phone | +24.90% | +17.49% |
| 1080p24 synthetic | +1.78% | -2.93% |

Matching both metrics requires the larger estimated size for each input.
The effect differs by content and the reference map increases the size at
equal PSNR on all three inputs. The recorded Mediana outputs independently
decode with exact normalized PTS and increasing DTS.

[Picture roles and fixed-B quality curves](anchor-external-map-fixed-b.jsonl)

### Grouped source CAVLC decoding

Two rotations in reverse order compare the original CAVLC decoder with
the grouped implementation during the same 30-minute Fast CABAC transcode.
Both Mediana builds use base QP25, B pictures, temporal quantization and
a 40-frame group queue. All processes are pinned to P cores 0 and 6.
Values are medians from the two rotations.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM | Other CPU (s) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, original decoder | 484.52 | 906.17 | 186.75 | 906,216,212 | 45.295282 | 0.987919 | 30.24 |
| Mediana, grouped CAVLC | 455.53 | 857.27 | 185.94 | 906,216,212 | 45.295282 | 0.987919 | 22.95 |
| FFmpeg/libx264 veryfast | 425.69 | 688.70 | 171.75 | 674,805,884 | 45.403264 | 0.990958 | 89.85 |

The grouped decoder changes elapsed time by -5.98%
and CPU time by -5.40% against the original decoder.
Elapsed and CPU change -13.10% and -12.93% in the first order,
then +1.60% and +2.86% in reverse order.
Both builds reproduce their earlier independently decoded transport hash
and the same 43,201-frame presentation timeline with strictly increasing DTS.
The grouped decoder uses 1.07× elapsed time,
1.24× CPU time and
1.34× transport bytes relative to the paired libx264 runs.
Pinned-core background activity varies throughout the measurements.

[Complete timings, settings and output checks](grouped-cavlc.json).

### B-picture deblocking at fixed quantizer

One complete before/after comparison on P cores 0 and 6 uses grouped source
CAVLC, Fast CABAC at base QP25 and a B-picture quantizer of 29. The current
encoder signals the configured deblocking filter on disposable B pictures
so the decoder can apply it during reconstruction.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM | Other CPU (s) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, anchors filtered | 433.15 | 823.20 | 168.25 | 906,216,212 | 45.295282 | 0.987919 | 14.00 |
| Mediana, anchors and disposable B pictures filtered | 398.73 | 774.10 | 176.38 | 906,216,212 | 45.421318 | 0.988343 | 8.44 |

The independently decoded output gains 0.126 dB PSNR and 0.000424 SSIM
at the same transport size. Both transports cover 43,201 pictures with
strictly increasing DTS and source-relative PTS within 1/180,000 s.
The timings are single observations from the filter-first order.
The additional filter runs in the decoder and the encoder work
changes only in B-slice header signaling.

[Full timings and output checks](bidirectional-deblocking.json) ·
[Cold HLS at two output sizes](../2026-12-02-h264-b-deblocking/README.md)

### B-picture quantizer sweep

The 180-second chapter is copied from the same 30-minute input before timing.
Every run uses P cores 2 and 4. The Mediana columns list base QP and B-picture
offset. x264 uses CRF. Each row is one complete process at its specified setting.

| Encoder | QP / B offset or CRF | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, anchor filter | 25 / +4 | 46.36 | 88.68 | 148.75 | 97,331,548 | 45.066402 | 0.987136 |
| Mediana, B filter | 25 / +4 | 44.89 | 84.83 | 138.88 | 97,331,548 | 45.278208 | 0.987901 |
| Mediana, B filter | 25 / +5 | 43.95 | 82.86 | 141.25 | 95,397,028 | 45.132792 | 0.987681 |
| Mediana, B filter | 25 / +6 | 40.67 | 77.04 | 145.50 | 93,709,916 | 44.987493 | 0.987440 |
| Mediana, B filter | 25 / +7 | 44.79 | 85.20 | 147.88 | 91,546,788 | 44.763458 | 0.987069 |
| Mediana, B filter | 26 / +3 | 71.52 | 89.29 | 141.12 | 88,900,500 | 44.671621 | 0.986300 |
| Mediana, B filter | 26 / +4 | 54.07 | 97.30 | 144.00 | 86,903,376 | 44.541375 | 0.986070 |
| x264 veryfast | 18.45 | 37.48 | 64.06 | 164.30 | 72,454,636 | 45.643569 | 0.990607 |
| x264 veryfast | 17.45 | 39.84 | 69.92 | 165.10 | 81,043,416 | 46.385063 | 0.991910 |
| x264 veryfast | 19.45 | 36.06 | 63.13 | 164.34 | 64,590,972 | 44.908163 | 0.989110 |

On this chapter, base QP25 with B offset +5 and filtering reduces the transport
size by 1.99% from the original QP25 control. PSNR increases by
0.066 dB and SSIM by 0.000545. Interpolation between the adjacent
x264 points on a logarithmic size scale gives 66.90 MB at the same PSNR.
The Mediana output is 42.6% larger than that estimate.

All ten outputs decode independently with 4,321 pictures, increasing DTS and
exact source-relative PTS. Peak RSS and CPU time cover only the timed encode
process including source decode and MPEG-TS writing.

[Individual timings, settings and validation](bidirectional-quantizer-chapter.json).

### Reference rate on the 180-second chapter

The same 4,321-picture source and P cores 2 and 4 are used for the
libx264 modes below. Each mode measures a CRF curve and tests a point near
the Mediana QP25, B offset +5 result of 95,397,028 bytes, 45.132792 dB
PSNR and 0.987681 SSIM. The table shows the actual outputs at the selected
CRFs. All video decodes and clock checks pass.

| Reference mode | CRF | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| veryfast | 19.145 | 31.14 | 53.39 | 164.33 | 66,900,552 | 45.131381 | 0.989590 |
| veryfast with MB-tree disabled | 19.214 | 29.05 | 52.78 | 142.74 | 80,927,608 | 45.130405 | 0.989649 |
| At most one B picture | 19.599 | 24.83 | 43.52 | 145.65 | 66,407,804 | 45.128756 | 0.989555 |
| At most one B picture with MB-tree disabled | 20.129 | 36.70 | 53.67 | 118.85 | 79,550,884 | 45.112283 | 0.989589 |
| MB-tree disabled with qcomp and pbratio fixed at 1 | 20.341 | 54.83 | 68.20 | 142.51 | 82,637,844 | 45.086619 | 0.989201 |
| Same fixed scales with at most one B picture | 20.441 | 35.08 | 60.95 | 119.41 | 80,869,516 | 45.075728 | 0.989220 |

At nearly identical PSNR, disabling MB-tree increases the ordinary
veryfast result by 21.0%. Restricting the maximum to one B picture changes
the result by −0.7% with MB-tree enabled. This setting still lets x264
choose the picture types. Fixing the nominal frame-level qcomp and
pbratio at 1 with MB-tree disabled gives the same direction of size
change. Elapsed and CPU are observed at each selected CRF on this chapter.

[Measured CRF curves and validation](x264-chapter-ablation.json).

### Adaptive B transforms at offset +5

The Native AOT encoder runs on P cores 0 and 6. Both modes use B
offset +5 and test base QP24, 25 and 26. Main
uses 4×4 prediction residuals. High enables the existing adaptive B
transform option. FFmpeg independently decodes every output and checks
source-relative PTS and increasing DTS.

Each row gives the Main / adaptive B observation at base QP25. The last
column interpolates adaptive B size at the Main result's PSNR and
SSIM and reports the larger of those two estimates.

| Source | Elapsed s | CPU s | Peak RSS MiB | MPEG-TS bytes | PSNR dB | SSIM | Size change at matched quality |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Recorded film, 865 pictures | 7.04 / 6.79 | 13.12 / 12.89 | 130.38 / 130.88 | 13,106,420 / 12,878,188 | 46.694112 / 46.703695 | 0.990219 / 0.990202 | -1.57% |
| Recorded scene join, 913 pictures | 6.91 / 7.42 | 13.36 / 13.63 | 126.25 / 131.88 | 14,525,820 / 14,455,132 | 46.007539 / 46.005155 | 0.991742 / 0.991724 | -0.23% |
| Portrait recording, 180 pictures | 6.07 / 5.95 | 10.70 / 10.41 | 152.62 / 144.25 | 3,433,820 / 3,299,964 | 46.591204 / 46.760625 | 0.984452 / 0.984519 | -5.49% |
| Synthetic motion, 432 pictures | 6.13 / 6.00 | 11.46 / 11.18 | 241.25 / 227.12 | 19,645,436 / 19,649,196 | 47.743660 / 47.740872 | 0.997440 / 0.997437 | +0.07% |
| Continuous chapter, 4,321 pictures | 46.60 / 48.66 | 89.06 / 91.57 | 140.75 / 143.25 | 95,397,028 / 93,189,156 | 45.132792 / 45.167869 | 0.987681 / 0.987698 | -2.42% |

[Measured quantizer curves and validation](adaptive-b-offset-excerpts.json).

### Complete transcode at B quantizer offset +5

This paired observation uses the full 43,201-picture input on P cores 0
and 6. Mediana uses base QP25, B deblocking and offset +5. FFmpeg uses
veryfast at CRF18.45.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM | Other CPU (s) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, B QP30 and B deblocking | 489.49 | 929.52 | 173.25 | 889,318,020 | 45.286854 | 0.988203 | 29.40 |
| FFmpeg/libx264 veryfast | 337.23 | 595.36 | 171.88 | 674,805,884 | 45.403264 | 0.990958 | 19.83 |

Against the original Mediana B QP29 benchmark, the result uses
1.86% fewer bytes with a -0.008 dB PSNR change and
+0.000284 SSIM change. Relative to the paired x264 run, it uses
1.45× elapsed time, 1.56× CPU and
1.32× transport bytes. These timings represent
the stated execution order, and the background CPU counters are recorded
for both arms.

The Mediana stream independently decodes all 43,201 pictures, with
increasing DTS and source-relative PTS within 1/180,000 s. The x264
transport reproduces its validated fingerprint and source-relative PTS
within 1/800 s.

[Full timings, settings and validation](bidirectional-quantizer-full.json).

### Complete transcode with CAVLC prefix lookup

One pair on P cores 0 and 6 uses base QP25, B deblocking and B quantizer
offset +5 in both builds. The prefix-lookup build runs first.

| Build | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | Other CPU (s) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Mediana control | 465.10 | 872.14 | 175.25 | 889,318,020 | 26.78 |
| Mediana with CAVLC prefix lookup | 432.57 | 834.45 | 164.38 | 889,318,020 | 11.50 |

CPU falls by 4.3% and elapsed time by 7.0% in this pair. The estimated
background CPU declines from 26.78 to 11.50 seconds on the pinned cores.
Both transports match the independently decoded 43,201-picture output
at 45.286854 dB PSNR and 0.988203 SSIM. Their DTS and PTS are identical.

Compared with the separately timed x264 CRF18.45 run above, the prefix
lookup observation uses 1.28× elapsed time, 1.40× CPU and 1.32× transport bytes.

[Full timings, settings and validation](cavlc-prefix-full.json).

### Complete transcode without reconstructing disposable B pictures

The control runs first on P cores 0 and 6. Both Native AOT builds use
the CAVLC prefix lookup, AVX2 grouped luma quantization, base QP25 and B
quantizer offset +5. The candidate emits CABAC syntax for non-reference
B pictures without inverse transforms or pixel writes.

| Build | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | Other CPU (s) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Mediana with B reconstruction | 457.25 | 872.21 | 170.25 | 889,318,020 | 15.37 |
| Mediana without B reconstruction | 436.70 | 825.75 | 165.62 | 889,318,020 | 20.70 |

Elapsed and CPU change by -4.5% and -5.3% in this pair.
Both transports match the independently decoded 43,201-picture output with
increasing DTS, PSNR 45.286854 dB and SSIM 0.988203. The separately timed
x264 run above gives candidate / x264 ratios of 1.29× elapsed and
1.39× CPU at 1.32× transport bytes.

[Full timings, settings and validation](nonreference-b-syntax-full.json).

## Parallel Baseline slices

One full observation on P cores 0 and 6 compares the optional
`ParallelSliceEncoding` setting with ordinary Baseline/CAVLC in the same
Native AOT executable and with FFmpeg on those cores. All three arms target
10 Mbit/s. The [bench operation](../../../../benchmarks/Mediana.MediaComparison/README.md)
accepts `slices` after the bitrate.

| Constrained Baseline mode | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, one slice | 630.434 | 867.31 | 59.12 | 2,319,424,996 | 47.090946 | 0.993003 |
| Mediana, two parallel slices | 584.020 | 910.11 | 60.25 | 2,319,425,184 | 47.071459 | 0.992980 |
| FFmpeg/libx264 veryfast | 295.415 | 501.01 | 138.84 | 2,276,271,664 | 48.889655 | 0.996267 |

Two slices cut elapsed time by 7.4% and use 4.9% more
CPU time. The transport changes by +188 bytes
and PSNR changes by -0.019 dB. Both Mediana modes preserve all
43,201 pictures and normalized PTS within 1/180000 s.
The parallel arm uses 1.98× the elapsed time of libx264 in this observation.
[Measurements and output checks](parallel-slices.json).

## CAVLC residual writing

Two paired Native AOT runs per excerpt use physical E cores 10 and 11.
The two builds differ only in how the CAVLC writer enumerates nonzero
coefficients. Both use buffered Baseline/CAVLC, a 10 Mbit/s target and one
slice per picture. Results are **previous writer / nonzero mask** medians.

| Source | Frames | Elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | ---: | ---: | ---: | ---: |
| 1280×720 film | 865 | 12.227 / 11.373 | 16.890 / 15.840 | 51.56 / 51.50 |
| 1280×720 with a source join | 913 | 13.603 / 13.098 | 19.140 / 18.600 | 49.13 / 49.19 |
| Synthetic 1920×1080 | 432 | 8.235 / 8.118 | 12.940 / 12.955 | 75.63 / 74.44 |
| Phone 1080×1920 | 180 | 7.635 / 7.586 | 12.970 / 12.760 | 72.25 / 71.25 |

Every transport matches the independently decoded fingerprint for its
source. The two writers produce identical frames, clocks and file size in
these runs.

### Complete 30-minute comparison

One matched observation uses two physical P cores (2 and 4) and the
same 720p24 input, target bitrate and buffer conditions as the Baseline
runs above. Both Mediana arms use one slice per picture.

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana, previous writer | 595.298 | 823.57 | 55.50 | 2,319,424,996 | 47.090946 | 0.993003 |
| Mediana, nonzero mask | 572.229 | 780.25 | 56.38 | 2,319,424,996 | 47.090946 | 0.993003 |
| FFmpeg/libx264 veryfast | 279.908 | 473.62 | 138.67 | 2,276,187,440 | 48.889780 | 0.996266 |

The mask reduces elapsed time by 3.9% and CPU time by 5.3%. Both
Mediana transports have the same SHA-256. Both engines produce all
43,201 pictures, strictly increasing DTS and normalized source PTS
within 1/180,000 s for Mediana and 1/800 s for FFmpeg. The current
Mediana arm takes 2.04× the reference elapsed time and 1.65× the CPU time.
[Measurements and output checks](residual-writer.json).

## Independent decode

Values are **Mediana / FFmpeg**. FFmpeg verified all 43,201 pictures of each
output against the source, in presentation order. The original Mediana CAVLC
output hash is the same in all four serial and buffered pairs. The Fast CABAC quality
check decoded complete outputs matching the timed SHA-256 values.

| Configuration | PSNR (dB) | SSIM |
| --- | ---: | ---: |
| Baseline/CAVLC, serial | 45.339201 / 48.890055 | 0.989317 / — |
| Baseline/CAVLC, buffered | 45.339201 / 48.890630 | 0.989317 / 0.996266 |
| Baseline/CAVLC, buffered with spatial P-macroblock analysis | 47.168226 / 48.888877 | 0.993259 / 0.996264 |
| Baseline/CAVLC, buffered with integer motion refinement limits | 47.090946 / 48.890213 | 0.993003 / 0.996265 |
| Fast CABAC, buffered | 45.404394 / 45.403264 | 0.987800 / 0.990958 |
| Fast CABAC, independent GOPs | 45.404394 / 45.403264 | 0.987800 / 0.990958 |

The buffered CAVLC and independent GOP pairs have strictly increasing output
DTS. After subtracting each stream's first PTS, the maximum source deviation
is 1/180,000 s for Mediana and 1/800 s for FFmpeg in these pairs.

[Process timings](measurements.jsonl) · [Decoded output checks](validation.jsonl) ·
[Input hashes, builds and exact command templates](metadata.json) ·
[Cold HLS transcoding](../2026-12-01-hls/README.md)

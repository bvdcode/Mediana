# Sustained H.264 transcoding with B pictures

[Sustained H.264 transcoding report](README.md#b-picture-experiments)

## Grouped source CAVLC decoding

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

## B-picture deblocking at fixed quantizer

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

## B-picture quantizer sweep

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

## Reference rate on the 180-second chapter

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

## Adaptive B transforms at offset +5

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

## Complete transcode at B quantizer offset +5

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

## Complete transcode with CAVLC prefix lookup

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

## Complete transcode without reconstructing disposable B pictures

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

# H.264 picture allocation and prediction partitions

## Aligned picture allocation

Mediana uses Fast CABAC QP25, temporal quantization, adaptive B luma and B
offset +5. FFmpeg/libx264 uses two threads, High Profile and the veryfast
preset. The x264 run limits groups to one disposable B picture, disables
adaptive B placement and the B pyramid, and fixes the keyframe interval at
two seconds. All 21 measured outputs use physical P cores 0 and 6. The
encoders have identical I/P/B labels and normalized PTS at every presentation
index. All DTS increase.

The 4,321-picture chapter from the 30-minute 720p24 source gives 45.167869 /
45.158805 dB PSNR and 0.987698 / 0.989566 SSIM for Mediana / x264 CRF19.499.
The MPEG-TS files are 93,189,156 / 65,996,460 bytes. Packet bytes below include
the H.264 payload and access-unit headers, outside MPEG-TS packet overhead.

| Picture type | Count | Mediana packet bytes | x264 packet bytes | Mediana PSNR (dB) | x264 PSNR (dB) |
| --- | ---: | ---: | ---: | ---: | ---: |
| I | 91 | 12,282,318 | 13,004,115 | 47.331 | 48.679 |
| P | 2,160 | 60,403,042 | 42,150,967 | 46.011 | 45.294 |
| B | 2,070 | 16,649,344 | 8,356,683 | 44.371 | 44.921 |

Per-type PSNR uses the pooled frame MSE from the independent FFmpeg decode.
At nearly equal overall PSNR, P pictures account for 70.7% of the excess
video bytes on this input. Mediana also places 0.72 dB more quality in these
P pictures and 0.55 dB less in the B pictures. Across all four inputs, P
pictures account for 67.3% to 78.4% of the excess near the PSNR match and
63.5% to 76.3% near the SSIM match.

| Input | Mediana minus x264 P-packet bytes at near PSNR | Mediana minus x264 P-packet bytes at near SSIM |
| --- | ---: | ---: |
| 720p24 film, 865 pictures | 2,631,634 | 3,224,495 |
| Portrait, 180 pictures | 234,214 | 384,337 |
| 1080p24 synthetic, 432 pictures | 2,416,659 | 2,977,419 |
| 720p24 chapter, 4,321 pictures | 18,252,075 | 23,671,187 |

The observed PSNR difference at the selected comparison points ranges from
−0.074 to +0.025 dB. The observed SSIM difference at its comparison points
ranges from −0.000082 to +0.000010.

[All measurements, decoded quality and clocks](picture-budgets.jsonl)

## Prediction tool ablations in x264

A separate experiment keeps veryfast's ordinary B placement and changes one
analysis tool at a time. The P arm disables subpartition search for P pictures
and the B arm disables it for B pictures. The 4×4 arm disables 8×8 transforms,
including the corresponding intra mode. All 52 observations use E cores 8
and 9. The actual x264 analysis flags are checked in the encoded access unit.
FFmpeg independently decodes each output and verifies presentation and decode
clocks. Size at the target PSNR or SSIM is interpolated between measured CRFs
on a logarithmic byte scale.

| Input | P search off, matched PSNR / SSIM | B search off, matched PSNR / SSIM | 8×8 transforms off, matched PSNR / SSIM |
| --- | ---: | ---: | ---: |
| Film | +1.20% / +1.14% | +1.32% / +1.18% | +0.49% / +0.82% |
| Portrait | −0.13% / −0.23% | +0.30% / −0.03% | −1.29% / +3.59% |
| Synthetic | +4.43% / +6.12% | +1.91% / +2.15% | −0.70% / +0.07% |
| Chapter | +1.99% / +1.94% | +1.66% / +1.50% | +0.41% / +0.46% |

Differences are against the corresponding default veryfast curve. The
chapter P-search ablation changes matched size by about 2%, compared with
the 41% MPEG-TS gap in the aligned-picture comparison above.

[Rate curves, encoder settings and decoded clocks](x264-partitions.jsonl) ·
[Source decoding profiles](../2026-12-02-h264-source-decoding/README.md) ·
[Full 30-minute baseline](../2026-12-02-sustained-avc-high/README.md)

## Rectangular P partitions in Mediana

One Native AOT build compares the ordinary Fast CABAC path and a bounded
16×8 / 8×16 search with independent motion vectors. Pictures containing a
split use per-block deblocking strengths. Temporal direct B prediction uses
the two co-located vectors when its future P picture signals a split. In
eight independent checks, all 988 I/P reference picture hashes match the
FFmpeg decode, including streams with B pictures.

| Input | Size at matched PSNR | Size at matched SSIM | CPU at QP25 | Peak RSS change at QP25 |
| --- | ---: | ---: | ---: | ---: |
| Film | −1.22% | −1.17% | +12.3% | +4.3% |
| Scene join | −1.65% | −1.63% | +9.1% | +0.7% |
| Portrait | +0.06% | +0.03% | +1.9% | +9.5% |
| Synthetic | −0.06% | +0.10% | +15.0% | −1.7% |
| Chapter | −1.93% | −1.84% | +11.4% | +0.1% |

Thirty complete transcodes at QP24 / 25 / 26 rotate on E cores 10 and 11.
The QP25 timings are one process per mode and input. Matched-size estimates
interpolate between measured quality points. All control files reproduce
their established complete digests. All outputs decode with increasing DTS
and maximum normalized PTS deviation of 1/180,000 s. The chapter uses
106.11 / 118.16 CPU s and 141.13 / 141.25 MiB for control / split. The small
size reduction comes with higher CPU on every input.

[Native AOT timing, reconstruction and output validation](mediana-partitions.jsonl)

## Early quantized P-skip in Fast CABAC

Before motion search, test the predicted P-skip vector when a neighbouring
P block already skipped. The early decision applies when the predicted luma
and chroma residuals quantize to zero. The moving arm probes eligible nonzero
vectors. The all arm also probes a zero vector when the existing stationary
check declines. The analysis reuses the quantized-residual check from the
rate-distortion mode.

All 45 measurements use physical P cores 0 and 6, with Fast CABAC,
adaptive B pictures, B offset +5 and base QPs 24 to 26. Every transport
decodes independently at the expected frame count and clocks. Control
files reproduce their previously verified digests. Matched size uses
logarithmic interpolation between measured quality points.

| Input | Moving vectors, matched PSNR / SSIM | All vectors, matched PSNR / SSIM | QP25 CPU change, moving / all |
| --- | ---: | ---: | ---: |
| Film | +0.03% / +0.06% | +0.40% / +0.09% | −2.0% / −4.7% |
| Scene join | −0.42% / −0.26% | +0.65% / +0.74% | −4.6% / +4.7% |
| Portrait | +0.20% / +0.24% | +0.59% / +0.29% | +1.7% / −1.2% |
| Synthetic | +0.05% / +0.15% | +0.23% / +1.07% | −3.1% / −3.7% |
| Chapter | −0.03% / −0.01% | +0.10% / +0.07% | −1.5% / −1.6% |

The QP25 column compares one observation per mode. On the chapter the
control, moving and all arms consume 79.25 / 78.06 / 77.95 CPU s,
43.90 / 43.86 / 43.55 elapsed s, and 138.25 / 136.88 / 142.38 MiB peak RSS.
The ordinary Fast CABAC path retains its existing decision policy.

[Measurements, quality curves and clocks](early-p-skip.jsonl)

## Separate quantizers by picture type

The input retains the same picture order and temporal block offsets.
Fast CABAC uses base QP25 and adaptive B luma. The control uses the
existing I and P quantizers and B offset +5. Each trial adjusts the I
and P picture quantizers by the offsets below. The B offset is swept
separately to bracket the control PSNR and SSIM where possible.

All 61 complete encodes use E cores 8 and 9. The controls reproduce
their established digests. Independent FFmpeg decoding covers 105,879
displayed pictures with exact normalized source PTS and increasing
output DTS. Each cell shows the estimated transport size change at
matched PSNR and matched SSIM, in that order. A dash indicates that the
measured B quantizers did not bracket the reference.

| Input | I unchanged, P +1 | I −1, P +1 | I −2, P +2 | I −2, P +3 |
| --- | ---: | ---: | ---: | ---: |
| Film | +1.77% / +10.71% | −0.45% / +5.50% | +1.66% / +9.91% | — |
| Portrait | −6.13% / −5.40% | −5.47% / −4.95% | −6.80% / −4.58% | −5.67% / −3.81% |
| Synthetic | −2.69% / −1.95% | −2.54% / −1.80% | −4.08% / −3.07% | −4.71% / −2.70% |
| Chapter | +2.57% / +8.62% | +1.33% / +5.23% | +9.55% / +16.55% | — |

One portrait point with I unchanged, P +1 and B offset +3 saves 4.64%
of actual TS bytes while increasing PSNR by 0.048 dB and SSIM by 0.000048.
The same I/P offsets on the chapter increase estimated size for both
quality metrics. The shared quantizer policy stays in place.

[All rate curves, resource use, output validation and measured near-quality points](role-quantizers.jsonl)

## B-picture prediction mode costs

The same Fast CABAC build rotates three modes at base QP24, QP25 and
QP26 with adaptive B luma and B offset +5. The modes keep the existing
motion search and compare the sample absolute differences alone, a fixed
single-list rate penalty, and a penalty based on the predictor-relative
motion-vector difference. Both penalties scale with the B-picture QP.
The vector penalty uses signed code lengths as an estimate of relative
syntax cost. It leaves the actual CABAC coding unchanged.

All 45 encodes on E cores 10 and 11 decode independently across
60,399 pictures, with increasing DTS and
normalized presentation clocks within half an MPEG-TS tick of the inputs.
The first two columns give the estimated transport size change at matched
PSNR and matched SSIM. The final column is one measured CPU observation at
QP25 for the vector estimate.

| Input | Fixed cost at matched PSNR / SSIM | Vector cost at matched PSNR / SSIM | QP25 CPU change with vector cost |
| --- | ---: | ---: | ---: |
| Film | -1.52% / -1.65% | -1.71% / -1.85% | +0.35% |
| Scene joins | -1.17% / -1.59% | -1.33% / -1.79% | +0.69% |
| Portrait | -1.19% / -1.58% | -1.74% / -2.33% | -1.09% |
| Synthetic | -0.17% / -0.12% | -0.20% / -0.05% | -0.52% |
| Chapter | -1.18% / -1.35% | -1.35% / -1.54% | -1.33% |

A second build computes the vector estimate only when the lowest possible
single-list cost can still improve on direct prediction. It retains the
winning difference for the syntax writer. All five QP25 transports match
the original vector-estimate fingerprints byte for byte.

The cold HLS pairs run on physical P cores 0 and 6. All 13
initialization-plus-fragment combinations in each arm decode independently.
The playlists, packet PTS, DTS and durations, and AAC packet hashes
match. Twelve out-of-order requests reproduce their respective complete
payloads. For the first segment, the table gives measurements at the
same QP and median resource use from three alternating requests per arm.

| Input / output | Size change | PSNR change (dB) | SSIM change | Elapsed (s), control / vector | CPU (s), control / vector | Peak RSS (MiB), control / vector |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Film 720p | -1.17% | +0.01604 | +0.000062 | 1.25 / 1.27 | 2.29 / 2.28 | 115.12 / 114.75 |
| Film 540p | -1.14% | +0.00095 | +0.000025 | 1.08 / 1.03 | 1.81 / 1.88 | 90.88 / 90.50 |
| Synthetic 1080p | -0.24% | -0.00492 | -0.000011 | 2.36 / 2.16 | 3.57 / 3.58 | 190.25 / 242.75 |
| Portrait 1080 × 1920 | -2.34% | -0.01281 | -0.000005 | 5.22 / 5.00 | 9.67 / 9.43 | 210.00 / 207.88 |
| Portrait 540 × 960 | -2.45% | -0.02224 | -0.000008 | 3.50 / 3.30 | 6.45 / 6.20 | 128.12 / 132.38 |

The largest observed memory change is on the synthetic source. At
nearly equal CPU the candidate's peak RSS ranges from 192.63 to 252.50 MiB,
compared with 184.50 to 200.75 MiB for the control. The library retains
the established prediction mode in these comparisons.

[Matched-quality rate curves](b-mode-cost.jsonl) ·
[HLS timings, playback, and transport fingerprints](b-rate-hls.jsonl)

### 1080p memory repeat

A separate cold-process comparison pins E cores 10 and 11 and rotates the
same two builds and two video queue capacities. Each cell gives the
median of four runs per arm. Every run reproduces its previously verified
segment. The HLS client reports cumulative managed allocations as well
as external peak RSS.

| Video queue capacity | Elapsed (s), control / vector | CPU (s), control / vector | Peak RSS (MiB), control / vector | Managed allocations (MiB), control / vector |
| --- | ---: | ---: | ---: | ---: |
| 40 | 2.83 / 2.68 | 4.90 / 4.79 | 215.12 / 188.12 | 269.02 / 227.98 |
| 60 | 2.75 / 2.66 | 4.81 / 4.77 | 208.00 / 214.38 | 256.41 / 267.34 |

Peak RSS changes direction between the two capacities. At the original
60-frame setting the second cohort shows a 6.38 MiB median increase,
compared with 52.50 MiB in the first cohort.

[Per-process timings, allocations and output fingerprints](b-rate-hls-memory.jsonl)

### Complete 30-minute B-picture rate comparison

Two reversed pairs use the 43,201-picture 720p24 source and physical
P cores 0 and 6. Both arms keep High adaptive B pictures, QP25 and a
B offset of +5. Each arm reproduces its MPEG-TS fingerprint. The
candidate independently decodes in full with increasing DTS. Its maximum
normalized PTS deviation from the source remains 1/180,000 second.

| Mode | Median elapsed (s) | Median CPU (s) | Median peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Existing B selection | 440.65 | 794.86 | 162.88 | 877,128,852 | 45.309214 | 0.988208 |
| Vector-priced B selection | 427.80 | 763.37 | 163.52 | 862,536,856 | 45.302062 | 0.988237 |

The vector estimate saves 1.66% of transport bytes at a PSNR change of
−0.007 dB and an SSIM change of +0.000029. In the first pair CPU rises
from 747.39 to 770.79 s. In the reversed pair it falls from 842.32 to
755.94 s. The runs with the least other CPU activity in each arm take
747.39 and 755.94 CPU seconds. The first pair and reversed pair give
different estimates of the CPU effect.

[Whole-input samples and quality](b-rate-full.jsonl) ·
[Matched x264 High profile reference](../2026-12-02-sustained-avc-high/README.md)

## Chroma bit allocation

Five sources are encoded with both chroma QP index offsets set to −4,
−2, +2 or +4. The same offsets are used by quantization, reconstruction
and deblocking. Tracing the PPS verifies the signalled offsets. Eight
checks independently compare the encoder's reconstructed references
with FFmpeg, including streams with and without B pictures. [ITU-T H.264, chroma quantizer derivation](https://www.itu.int/rec/dologin_pub.asp?id=T-REC-H.264-202408-I%21%21PDF-E&lang=e&type=items#page=209)

Fifty-two complete outputs are measured on E cores 8 and 9. Each
preserves the presentation cadence and increasing DTS. The rate curves
interpolate to the corresponding zero-offset QP25 output's aggregate
PSNR or SSIM. The table gives the smallest output size change found at
each quality measurement. Each minimum can use a different offset.

| Source | Best size change at matched PSNR | Best size change at matched SSIM |
| --- | ---: | ---: |
| Film | +1.09% | −0.82% |
| Scene join | +0.92% | −2.36% |
| Portrait | +0.90% | +0.88% |
| Synthetic 1080p | +0.39% | −2.49% |
| 180-second chapter | +0.75% | −1.06% |

The zero-offset setting gives the smallest size at matched PSNR across
the tested sources. At the same base QP, the chapter's +4 setting drops
to 85.4 MB from 91.9 MB, with PSNR falling from 45.167 to 44.460 dB.
Per-plane metrics distinguish the chroma loss from the luma change.

[Chroma quality points and reconstruction checks](chroma-allocation.jsonl) ·
[B-picture product implementation and HLS results](../2026-12-03-h264-b-motion/README.md)

## Current Mediana and x264 rate–quality curves

Both encoders consume the same source pixels for each input and produce
MPEG-TS with independent output decoding and clock checks. Mediana uses
Fast CABAC, adaptive B transforms and B motion pricing at QP24–26 with
B offset +5. FFmpeg uses High profile libx264 `veryfast` with two threads
and a two-second closed GOP. All runs use E cores 10 and 11.

The table uses the measured Mediana QP25 output for each source.
The size columns compare Mediana with the reference curve interpolated
at the same decoded quality. The last two columns give the
reference quality difference when interpolated to the same package size.
Size is interpolated logarithmically. Values outside a measured bracket
are reported as outside the curve.

| Source | Mediana bytes at equal PSNR | Mediana bytes at equal SSIM | x264 PSNR change at equal bytes (dB) | x264 SSIM change at equal bytes |
| --- | ---: | ---: | ---: | ---: |
| Film | +34.5% | +49.9% | +1.897 | +0.004066 |
| Scene join | +38.9% | +53.7% | +1.674 | +0.002998 |
| Portrait | +5.4% | +15.9% | +0.093 | +0.000610 |
| Synthetic 1080p | +27.2% | +37.7% | +2.757 | +0.001347 |
| 180-second chapter | +37.3% | +56.8% | +2.031 | +0.005325 |

[35 decoded operating points and matched-quality comparisons](combined-rate-curves.jsonl) · [Cold HLS comparisons](../2026-12-03-hls-combined/README.md)

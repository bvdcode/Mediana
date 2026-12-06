# H.264 B-picture transforms and quantization

[Sustained H.264 transcoding report](README.md#b-picture-experiments)

## Adaptive transform observation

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

## Adaptive B transform at B offset +5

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

## High-profile comparison with libx264 veryfast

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

## Anchor quantization at matched PSNR and SSIM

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

## Smoother temporal quantizer range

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

## Reference quantizer map at equal picture roles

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

## Reference quantizer map at fixed B QP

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

# AV1 Main encoding with near spatial motion

[AV1 reports](../../reports-av1.md) ·
[Video encoding workloads](../../video-encoding.md) ·
[Quarter-sample baseline](../2026-12-10-av1-subpixel-encode/README.md)

The single-reference encoder considers the second spatial predictor for the
current block. A winning candidate uses NEARMV with the first near reference
index and carries no motion-vector delta. Integer and fractional
predictors use the same sampling and residual paths as the other motion modes.
[AV1 inter mode syntax](https://aomediacodec.github.io/av1-spec/#inter-frame-mode-info-syntax) ·
[libaom reference mode decoding](https://aomedia.googlesource.com/aom/+/refs/tags/v3.8.2/av1/decoder/decodemv.c)

All timed processes encode and close complete MP4s. Both Mediana builds use
.NET 11 Linux x64 Native AOT. Each workload has three rotated repetitions,
pinned to the same logical CPU on an Intel Core i5-12450H. FFmpeg 6.1.1
uses one libaom 3.8.2 encoder thread. The GOP and source pictures are fixed
within a workload. The PSNR and payload targets independently choose the
closest measured Mediana quantizer to the libaom reference.

## Reference and Mediana results

Cells give quantizer / median CPU seconds / elapsed seconds / peak RSS
in decimal MB / video payload bytes / MP4 bytes / PSNR dB / SSIM.

| Input / target | libaom | Mediana first spatial candidate | Mediana near search |
| --- | ---: | ---: | ---: |
| Xiph Foreman, 352×288 / PSNR | — / 19.88 / 19.89 / 70.0 / 1,328,981 / 1,331,075 / 42.346 / 0.977824 | 64 / 3.97 / 3.99 / 15.1 / 3,563,720 / 3,568,094 / 42.375 / 0.976488 | 64 / 4.09 / 4.11 / 15.1 / 3,446,762 / 3,451,136 / 42.397 / 0.976587 |
| Xiph Foreman, 352×288 / size | — / 19.88 / 19.89 / 70.0 / 1,328,981 / 1,331,075 / 42.346 / 0.977824 | 136 / 2.94 / 2.95 / 15.1 / 1,334,720 / 1,339,094 / 36.315 / 0.930928 | 130 / 3.21 / 3.22 / 15.1 / 1,338,116 / 1,342,490 / 36.944 / 0.938263 |
| Xiph Ducks Take Off, 1280×720 / PSNR | — / 40.25 / 40.95 / 225.0 / 2,701,053 / 2,702,347 / 35.047 / 0.940267 | 126 / 12.05 / 12.07 / 21.0 / 9,669,856 / 9,671,815 / 35.035 / 0.935681 | 126 / 11.93 / 11.94 / 21.1 / 9,494,804 / 9,496,763 / 35.025 / 0.935156 |
| Xiph Ducks Take Off, 1280×720 / size | — / 40.25 / 40.95 / 225.0 / 2,701,053 / 2,702,347 / 35.047 / 0.940267 | 189 / 7.83 / 8.46 / 22.5 / 2,736,172 / 2,738,131 / 29.555 / 0.836659 | 189 / 8.61 / 8.62 / 22.5 / 2,679,022 / 2,680,981 / 29.472 / 0.834567 |
| UVG Bosphorus, 1920×1080 / PSNR | — / 52.89 / 53.18 / 368.6 / 1,425,236 / 1,426,598 / 42.044 / 0.967547 | 107 / 21.98 / 22.00 / 27.9 / 7,928,771 / 7,930,974 / 42.077 / 0.964019 | 107 / 25.28 / 25.52 / 30.7 / 7,507,921 / 7,510,124 / 42.030 / 0.963677 |
| UVG Bosphorus, 1920×1080 / size | — / 52.89 / 53.18 / 368.6 / 1,425,236 / 1,426,598 / 42.044 / 0.967547 | 219 / 15.60 / 15.73 / 30.4 / 1,442,462 / 1,444,665 / 33.772 / 0.864483 | 218 / 15.67 / 15.68 / 30.5 / 1,422,317 / 1,424,520 / 33.810 / 0.865490 |

## Change within Mediana

| Input / target | Payload change | PSNR change, dB | Median CPU change |
| --- | ---: | ---: | ---: |
| Xiph Foreman / PSNR | -3.3% | +0.022 | +3.0% |
| Xiph Foreman / size | +0.3% | +0.629 | +9.2% |
| Xiph Ducks Take Off / PSNR | -1.8% | -0.010 | -1.0% |
| Xiph Ducks Take Off / size | -2.1% | -0.083 | +10.0% |
| UVG Bosphorus / PSNR | -5.3% | -0.046 | +15.0% |
| UVG Bosphorus / size | -1.4% | +0.039 | +0.4% |

At the Bosphorus PSNR point, baseline CPU observations range from 20.72
to 30.11 seconds and near-search observations from 24.43 to 26.34 seconds.
The new median CPU time is 48% of libaom's on this workload. The video
payload is 5.27 times the size of libaom's at comparable PSNR.

The PSNR and SSIM compare every picture to the source. For every distinct
Mediana comparison, libdav1d and Mediana decode all native samples to
identical frame hashes. Frame counts and relative presentation clocks
match the original Y4M. Both later repetitions reproduce the full MP4
fingerprints from the independently verified observation.

[Process timings](measurements.jsonl) · [Earlier build timings](before-after-measurements.jsonl) ·
[Complete output checks](validation.jsonl) · [Calibration](calibration.jsonl) ·
[Fixed-quantizer pilot](fixed-quantizer-pilot.jsonl) · [Builds and inputs](metadata.json)

## Libaom coding-block size control

One additional libaom observation per setting constrains coding-block
sizes with `min-partition-size=8:max-partition-size=8` and disables
the rectangular, AB and 1:4 partition options. Each pair uses the
same source, GOP, thread count and speed setting on logical CPU 2.
The CRF is calibrated to the closest observed PSNR. Results show the
unconstrained / constrained libaom pair. These observations isolate
the effect of libaom's partition search range on the tested clips.

| Input | CRF | PSNR dB | Video payload bytes | Size change |
| --- | ---: | ---: | ---: | ---: |
| Xiph Foreman | 30 / 30 | 42.346 / 42.396 | 1,328,981 / 1,388,567 | +4.5% |
| UVG Bosphorus | 32 / 30 | 42.044 / 41.967 | 1,425,236 / 2,077,269 | +45.7% |

Repeat the reference command with
`-aom-params min-partition-size=8:max-partition-size=8:enable-rect-partitions=0:enable-ab-partitions=0:enable-1to4-partitions=0`
and the listed CRF. [Observed calibration and output checks](libaom-partition-control.jsonl) ·
[libaom 3.8.2 encoder settings](https://aomedia.googlesource.com/aom/+/refs/tags/v3.8.2/av1/arg_defs.c)

## Reproduction

Use the source preparation and reference commands from the
[quarter-sample baseline](../2026-12-10-av1-subpixel-encode/README.md#reproduction).
Build `Mediana.OperationComparison` for Linux x64 Release Native AOT at
`df6906d5` and `c8a86342`. Pin both executables
and the reference to the recorded core. Run
`av1-encode INPUT OUTPUT FRAME_COUNT QINDEX GOP` in the recorded process
order. Check video payload sizes, full native frame hashes, source-relative
presentation clocks, PSNR and SSIM after timing.

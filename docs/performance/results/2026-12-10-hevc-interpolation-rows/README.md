# HEVC interpolation source rows

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Previous CPU profile](../2026-12-10-hevc-deblocking/README.md)

Fractional filter phases store their paired coefficients once. Horizontal
filters read 9- through 15-bit interior samples directly. The 8-bit SSSE3
path shuffles each in-bounds byte window into adjacent pairs for four or
eight output samples. The border path extends source rows. Full 16-bit
source samples use 32-bit intermediates.
[ITU-T H.265 §8.5.3.3](https://www.itu.int/rec/T-REC-H.265)

The HEVC suite passes 190 tests. All 1,280 independent HM interpolation cases
compare complete output, including borders and fractional phases. The
interpolation tests also pass with hardware intrinsics disabled. The 12-,
13- and 15-bit checks verify unrounded intermediate values at maximum input
codes.

## Paired complete decode

The runner uses Linux x64 .NET 11 Native AOT builds and logical CPUs 2 and 4
of an Intel Core i5-12450H. The before-and-after measurements use three
alternating fresh-process pairs per input. Both builds read to EOF and write
the same native frame hashes and MP4 presentation clocks. FATE Annex B
provides no container timing.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| FATE AMP, 2560×1600 | 3.941 s / 3.938 s / 81.4 MB | 3.845 s / 3.842 s / 82.3 MB | -2.4% |
| FATE Main 4:2:2 10 | 2.355 s / 2.352 s / 93.3 MB | 2.272 s / 2.272 s / 92.5 MB | -3.5% |
| Xiph Crowd Run Main 10, 1080p50 | 6.584 s / 6.577 s / 78.2 MB | 6.117 s / 6.112 s / 77.3 MB | -7.1% |
| Xiph Foreman Main, CIF | 0.598 s / 0.592 s / 23.7 MB | 0.593 s / 0.579 s / 23.7 MB | -0.9% |

[Before and after measurements](direct-measurements.jsonl) · [Frame verification](direct-validation.jsonl) · [Commands](direct-metadata.json)

## FFmpeg comparison

FFmpeg 6.1.1 uses the same affinity, two HEVC decoder threads and one
rawvideo output thread. All paired native frame hashes match. Values are
medians.

| Input | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| FATE AMP, 2560×1600 | 2.013 s / 1.249 s / 198.4 MB | 3.873 s / 3.869 s / 82.3 MB |
| FATE Main 4:2:2 10 | 1.380 s / 0.908 s / 219.5 MB | 2.228 s / 2.226 s / 92.8 MB |
| Xiph Crowd Run Main 10, 1080p50 | 3.825 s / 2.246 s / 191.0 MB | 6.064 s / 6.061 s / 74.8 MB |
| Xiph Foreman Main, CIF | 0.325 s / 0.243 s / 69.6 MB | 0.594 s / 0.573 s / 24.1 MB |

[FFmpeg comparisons](measurements.jsonl) · [Frame verification](validation.jsonl) · [Commands](metadata.json)

## CPU profile

One fresh process per build and input captures a separate CPU profile at a
nominal 2,503 μs interval. Instruction pointers are resolved against the
Native AOT ELF symbols.

| Input | Revision | Samples | Interpolation | Row expansion |
| --- | --- | ---: | ---: | ---: |
| AMP_A_Samsung_6.bit | `eaa44daa` | 1,630 | 349 | 37 |
| AMP_A_Samsung_6.bit | `a06ae856` | 1,581 | 285 | 37 |
| crowd-run-main10.mp4 | `eaa44daa` | 2,631 | 569 | 114 |
| crowd-run-main10.mp4 | `a06ae856` | 2,420 | 385 | 10 |

[Profile counts](profile.json)

All 182 previously verified FATE inputs produce the same native output
across 9,286 pictures.
[Per-input validation](fate-verification.jsonl)

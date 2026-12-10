# HEVC intra reference reads and reconstruction stores

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Previous multiview base-layer measurements](../2026-12-10-hevc-base-layer/README.md)

Intra prediction reads border samples in four-sample availability cells.
Each cell shares one prediction-region and constrained-intra decision. The
picture edge and the common corner have independent checks. A complete border
goes directly to the predictor. Missing cells use the existing substitution
order. [ITU-T H.265 §§6.4.1 and 8.4.4.2](https://www.itu.int/rec/T-REC-H.265) ·
[HM 18.0 intra reference implementation](https://vcgit.hhi.fraunhofer.de/jvet/HM/-/blob/HM-18.0/source/Lib/TLibCommon/TComPattern.cpp)

The reconstruction store adds four signed prediction and residual samples
at a time and clips the sums to the component precision. Eight-bit output
uses saturating SSE2 packs where available. Word output uses vector clipping
and narrowing. The scalar path retains the same sample values and availability
publication order.

## Paired Native AOT builds

Three alternating fresh-process pairs use logical CPUs 2 and 4 of an
Intel Core i5-12450H. Both Linux x64 .NET 11 Native AOT builds decode to EOF.
The three multiview inputs write native YUV. The other inputs write native
frame hashes. Only the MP4 carries container times. Reported values are medians.

| Input | Pictures | `ed6e2e0f` CPU / elapsed / peak RSS | `a1831ad9` CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: | ---: |
| `MVHEVCS_B.bit` | 64 | 1.116 s / 1.105 s / 19.7 MB | 0.831 s / 0.830 s / 19.4 MB | -25.5% |
| `MVHEVCS_A.bit` | 48 | 0.384 s / 0.378 s / 26.5 MB | 0.371 s / 0.364 s / 27.8 MB | -3.5% |
| `MVHEVCS_H.bit` | 50 | 0.943 s / 0.932 s / 45.0 MB | 0.862 s / 0.851 s / 41.7 MB | -8.5% |
| `crowd-run-main10.mp4` | 120 | 6.082 s / 6.076 s / 72.1 MB | 5.937 s / 5.930 s / 73.8 MB | -2.4% |
| `AMP_A_Samsung_6.bit` | 60 | 3.902 s / 3.899 s / 82.1 MB | 3.691 s / 3.688 s / 87.7 MB | -5.4% |
| `Main_422_10_A_RExt_Sony_1.bin` | 24 | 2.280 s / 2.276 s / 84.5 MB | 2.137 s / 2.134 s / 92.5 MB | -6.3% |
| `DSLICE_B_HHI_5.bit` | 50 | 1.122 s / 1.121 s / 45.6 MB | 1.071 s / 1.070 s / 49.4 MB | -4.6% |
| `CIP_A_Panasonic_3.bit` | 2 | 0.015 s / 0.016 s / 19.3 MB | 0.014 s / 0.014 s / 19.4 MB | -5.3% |

[Individual measurements](direct-measurements.jsonl) · [Validation](direct-validation.jsonl) · [Commands](direct-metadata.json)

### Grouped reference reads alone

| Input | Pictures | Earlier CPU / elapsed / peak RSS | `f3802cd7` CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: | ---: |
| `MVHEVCS_B.bit` | 64 | 1.099 s / 1.090 s / 19.8 MB | 0.882 s / 0.880 s / 19.8 MB | -19.7% |
| `MVHEVCS_A.bit` | 48 | 0.382 s / 0.375 s / 26.3 MB | 0.370 s / 0.367 s / 26.5 MB | -3.3% |

[Individual measurements](group-measurements.jsonl) · [Validation](group-validation.jsonl) · [Commands](group-metadata.json)

## FFmpeg comparison

FFmpeg 6.1.1 uses the same affinity, two decode threads and one rawvideo
output thread. The outputs match on every native sample and, where available,
container timestamp and duration. The two-picture constrained intra input
includes startup time.

| Input | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: |
| `MVHEVCS_B.bit` | 64 | 0.282 s / 0.284 s / 79.8 MB | 0.816 s / 0.805 s / 19.7 MB |
| `MVHEVCS_A.bit` | 48 | 0.169 s / 0.169 s / 87.0 MB | 0.364 s / 0.361 s / 26.1 MB |
| `MVHEVCS_H.bit` | 50 | 0.380 s / 0.377 s / 117.6 MB | 0.868 s / 0.865 s / 47.8 MB |
| `crowd-run-main10.mp4` | 120 | 3.846 s / 2.375 s / 191.0 MB | 5.893 s / 5.896 s / 78.9 MB |
| `AMP_A_Samsung_6.bit` | 60 | 1.987 s / 1.196 s / 198.6 MB | 3.661 s / 3.657 s / 87.7 MB |
| `Main_422_10_A_RExt_Sony_1.bin` | 24 | 1.382 s / 0.907 s / 210.5 MB | 2.130 s / 2.127 s / 99.4 MB |
| `DSLICE_B_HHI_5.bit` | 50 | 0.773 s / 0.545 s / 137.4 MB | 1.068 s / 1.067 s / 49.0 MB |
| `CIP_A_Panasonic_3.bit` | 2 | 0.054 s / 0.055 s / 79.8 MB | 0.014 s / 0.014 s / 19.4 MB |

[Individual measurements](measurements.jsonl) · [Validation](validation.jsonl) · [Commands](metadata.json)

All 9,522 previously verified FATE pictures retain exact native output across
188 inputs. Four inputs output the verified base view. The HEVC suite
passes 202 tests, including transform-block clipping at eight through
sixteen bits and reference handling at picture edges. The 13 picture-storage
tests also pass with hardware intrinsics disabled.
[Per-input FATE checks](fate-verification.jsonl)

All 1,034 pictures across 49 ITU Range Extensions inputs retain their
reference output. FFmpeg verifies 31 streams. Published ITU digests
verify the remaining 18, including 16-bit and mixed-precision inputs.
[Per-input ITU checks](itu-range-verification.jsonl)

## CPU profile

Each build runs `MVHEVCS_B.bit` three additional times with a nominal
2,503 μs process CPU sampling interval. Every run produces the same native
YUV SHA-256. The counts below use executable leaf symbols.

| Revision | Total samples | Border reads and region checks | Reconstruction stores |
| --- | ---: | ---: | ---: |
| `ed6e2e0f` | 1,418 | 221 | 112 |
| `f3802cd7` | 1,176 | 51 | 136 |
| `a1831ad9` | 1,065 | 40 | 30 |

[Sample counts and binary fingerprints](profile.json)

## Memory verification

The initial Main 4:2:2 10 comparison produces median peak RSS of 84.5 MB
and 92.5 MB. Seven additional pairs produce medians of 84.5 MB and 84.4 MB.
Their respective ranges are 83.8–93.1 MB and 83.2–92.7 MB. Median total
managed allocations are 67.8 MB and 67.1 MB. Live media buffers observed
at frame output peak at 57.0 MB on both revisions in all seven pairs.
[Individual process measurements](memory-control-measurements.jsonl) ·
[Allocation counters](memory-control-allocations.jsonl) ·
[Validation](memory-control-validation.jsonl) · [Commands](memory-control-metadata.json)

[Managed allocations and live media buffers for the initial eight inputs](allocation-measurements.jsonl)

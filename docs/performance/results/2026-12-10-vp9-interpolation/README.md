# Packed multiply-add for VP9 interpolation

[VP9 decoding](../../../vp9.md) · [Video performance](../../video-vpx.md) ·
[VP9 specification, block inter prediction](https://storage.googleapis.com/downloads.webmproject.org/docs/vp9/vp9-bitstream-specification-v0.7-20170222-draft.pdf) ·
[libvpx AVX2 interpolation](https://github.com/webmproject/libvpx/blob/v1.13.1/vpx_dsp/x86/vpx_subpixel_8t_intrin_avx2.c)

Each SIMD lane accumulates all eight products in 32-bit arithmetic and
rounds once per separable pass. Interleaved pairs of samples and coefficients
use one packed multiply-add instruction per pair. SSE2 processes four columns
at a time. AVX2 can process eight columns in supported builds. Both paths use
the full signed coefficient precision. Scalar tails and the portable vector
path preserve the same rounding and clipping. Border extension and scaled
references use the existing coordinate rules. The kernel consumes the current
row spans without allocating a padded copy.

All 96 VP9 tests pass in the normal execution mode, with AVX2 disabled and
with all hardware intrinsics disabled. The added direct checks sweep all
fractional phases on the four filter tables and compare boundary and clipping
results at eight, ten and twelve bits.

## Paired Native AOT builds

Three alternating fresh-process pairs use logical CPU 2 of an Intel Core
i5-12450H. Both Linux x64 .NET 11 Native AOT builds use the default
instruction set. The published candidate executes the SSE2 multiply-add path.
Figures are medians. All 860 frame hashes, PTS
and durations match across the two Mediana builds. Both read each input to EOF.

The workload includes two [Xiph alpha sequences](../2026-12-10-vp9-alpha/README.md)
and four existing [Xiph and UVG sources](../2026-12-06-vp9-sustained/README.md).

| Input | `3eb69deb` CPU / elapsed / peak RSS | `87ca0d44` CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| Xiph alpha, 720p50 | 5.413 s / 5.439 s / 47.4 MB | 4.790 s / 4.790 s / 51.2 MB | -11.5% |
| Xiph alpha, 1080p50 | 15.895 s / 15.901 s / 86.6 MB | 13.860 s / 13.867 s / 86.1 MB | -12.8% |
| Xiph Foreman, CIF 8-bit 4:4:4 | 1.259 s / 1.260 s / 23.2 MB | 1.089 s / 1.090 s / 23.1 MB | -13.5% |
| UVG Bosphorus, 720p 8-bit 4:4:4 | 4.216 s / 4.217 s / 39.2 MB | 3.427 s / 3.428 s / 38.4 MB | -18.7% |
| UVG Bosphorus, 1080p 10-bit 4:2:0 | 6.005 s / 6.006 s / 58.1 MB | 5.568 s / 5.569 s / 58.3 MB | -7.3% |
| UVG Bosphorus, 540p 12-bit 4:4:4 | 2.529 s / 2.534 s / 39.2 MB | 2.362 s / 2.363 s / 38.9 MB | -6.6% |

| Input | Before allocation / live buffers at output | After allocation / live buffers at output |
| --- | ---: | ---: |
| Xiph alpha, 720p50 | 43.57 MB / 27.31 MB | 50.34 MB / 27.31 MB |
| Xiph alpha, 1080p50 | 100.42 MB / 54.57 MB | 100.43 MB / 54.57 MB |
| Xiph Foreman, CIF 8-bit 4:4:4 | 5.43 MB / 2.16 MB | 5.36 MB / 2.16 MB |
| UVG Bosphorus, 720p 8-bit 4:4:4 | 26.59 MB / 16.80 MB | 26.60 MB / 16.80 MB |
| UVG Bosphorus, 1080p 10-bit 4:2:0 | 51.77 MB / 33.58 MB | 51.77 MB / 33.58 MB |
| UVG Bosphorus, 540p 12-bit 4:4:4 | 24.26 MB / 14.70 MB | 24.25 MB / 14.70 MB |

[Process measurements](paired-measurements.jsonl) · [Validation](paired-validation.jsonl) ·
[Allocation counters](allocation-measurements.jsonl) · [Commands](paired-metadata.json) ·
[Build identities](builds.json)

## FFmpeg on one logical CPU

The reference uses one decoder thread and one rawvideo output thread. FFmpeg
6.1.1 uses libvpx-vp9 on alpha and its native VP9 decoder on opaque inputs.
All native picture hashes match. Both Xiph alpha inputs also match PTS and
durations exactly. On the four opaque inputs, container-clock rounding
changes the presentation times by at most 0.501 ms.

| Input | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / FFmpeg CPU |
| --- | ---: | ---: | ---: | ---: |
| Xiph alpha, 720p50 | 100 | 1.873 s / 1.874 s / 75.6 MB | 4.833 s / 4.834 s / 47.8 MB | 2.58× |
| Xiph alpha, 1080p50 | 100 | 5.094 s / 5.109 s / 100.9 MB | 14.476 s / 14.481 s / 86.8 MB | 2.84× |
| Xiph Foreman, CIF 8-bit 4:4:4 | 300 | 0.482 s / 0.483 s / 57.7 MB | 1.306 s / 1.348 s / 23.5 MB | 2.71× |
| UVG Bosphorus, 720p 8-bit 4:4:4 | 120 | 1.573 s / 1.574 s / 92.0 MB | 3.574 s / 3.574 s / 38.8 MB | 2.27× |
| UVG Bosphorus, 1080p 10-bit 4:2:0 | 120 | 3.272 s / 3.278 s / 140.9 MB | 5.760 s / 5.761 s / 58.6 MB | 1.76× |
| UVG Bosphorus, 540p 12-bit 4:4:4 | 120 | 1.542 s / 1.543 s / 96.1 MB | 2.484 s / 2.488 s / 39.6 MB | 1.61× |

[Process measurements](reference-measurements.jsonl) · [Validation](reference-validation.jsonl) ·
[Commands](reference-metadata.json) · [Clock differences](clocks.jsonl)

## Original FATE inputs

All 2,027 pictures on 225 VP9 WebM vectors retain the same native
frame hashes and clocks. The additional FATE HDR10+ sample has BlockAddID 4
with no positive track maximum. Both Mediana builds reject that packet.
FFmpeg identifies the BlockAdditional payload as HDR10+ metadata.

[Per-input verification](fate-verification.jsonl) · [HDR10+ packet facts](fate-hdr10-plus.json) ·
[Subsequent HDR10+ decode verification](../2026-12-10-webm-hdr10-plus/README.md)

## Native CPU samples

One separate run per build and input uses logical CPU 0 and a nominal
2,503 µs sampling interval. All four complete output files match the timed
runs. Counts cover the interior interpolation symbol and the packed
multiply-add kernel.

| Input | Before interpolation / all samples | After interpolation / all samples |
| --- | ---: | ---: |
| Xiph alpha, 720p50 | 541 / 2,473 | 276 / 2,233 |
| Xiph alpha, 1080p50 | 1,431 / 6,932 | 745 / 6,489 |

[Native symbol samples](profile.json)

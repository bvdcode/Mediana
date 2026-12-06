# AV1 subpixel motion interpolation

The decoder reuses the horizontal interpolation kernel while the fractional
phase stays constant. It trims zero coefficients at the ends of the kernels
and caches the horizontally filtered rows required by the vertical pass.
Horizontal SIMD processes eight byte samples or four high-depth samples per
iteration over the valid source span. Vertical SIMD processes four adjacent
columns. Fractional scaling and edge extension preserve the specified
sample coordinates and rounding.
[AV1 block inter prediction](https://aomediacodec.github.io/av1-spec/#block-inter-prediction-process)

Both Mediana consumers use .NET 11 Native AOT on Linux x64. The baseline is
`47f6e165` and the optimized source is `aca8360d`. FFmpeg 6.1.1 used libdav1d with
two input decoder threads and one output thread. Each series uses three
alternating fresh-process pairs pinned to logical CPUs 2 and 4 on an
Intel Core i5-12450H. The input files, Mediana binaries and temporary frame hash
outputs were on RAM-backed storage. Timed operations demux and decode from
start to end and write hashes of native YUV planes. Frame hashes, presentation
timestamps and durations are compared outside timing.

| Input | Precision and dimensions | Frames | Input provenance |
| --- | --- | ---: | --- |
| UVG Bosphorus | 8-bit 4:2:0, 1920 × 1080 | 120 | [UVG decode check](../2026-12-06-av1-uvg/README.md) |
| Foreman | 8-bit 4:2:0, 352 × 288 | 300 | [Initial corpus comparison](../2026-12-06-video-corpus/README.md) |
| Motion test sequence | 10-bit 4:2:0, 960 × 540 | 144 | [CDEF comparison](../2026-12-06-av1-cdef-vector/README.md) |

The AV1 test suite includes 1,890 independent inter prediction cases at 8, 10 and
12 bits covering scaled references, rounding, borders and compound prediction.
Both the normal and scalar test runs pass all 585 AV1 tests.

## Mediana before and after

Each result shows the median CPU time, elapsed time and peak RSS. The complete
native frame output matched before and after for every pair.

| Input | Before | After | CPU change |
| --- | ---: | ---: | ---: |
| UVG Bosphorus | 20.111 s / 20.130 s / 67.5 MB | 11.473 s / 11.477 s / 64.7 MB | −42.9% |
| Foreman | 3.437 s / 3.426 s / 23.9 MB | 3.083 s / 3.072 s / 22.2 MB | −10.3% |
| Motion test sequence | 3.019 s / 3.012 s / 41.7 MB | 2.874 s / 2.907 s / 41.8 MB | −4.8% |

[Before and after measurements](before-after-measurements.jsonl) ·
[Frame verification](before-after-validation.jsonl) · [Run metadata](before-after-metadata.json)

## Optimized Mediana and FFmpeg

Each result shows the median CPU time, elapsed time and peak RSS.
All 564 frames per pair match the reference in native samples and timing.

| Input | FFmpeg / libdav1d | Mediana | Mediana / reference CPU |
| --- | ---: | ---: | ---: |
| UVG Bosphorus | 1.765 s / 1.194 s / 137.5 MB | 11.517 s / 11.534 s / 67.8 MB | 6.53× |
| Foreman | 0.477 s / 0.308 s / 58.4 MB | 3.079 s / 3.065 s / 24.1 MB | 6.45× |
| Motion test sequence | 0.941 s / 0.707 s / 94.1 MB | 2.842 s / 2.844 s / 41.4 MB | 3.02× |

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Run metadata](metadata.json)

## Decoder profile

A separate Bosphorus run sampled Native AOT worker stacks with GDB at
randomized 35–65 ms intervals. Of 224 observations with AV1 on the stack, 57
had deblocking as the leaf, 48 had an inverse transform, and 47
had motion convolution or one of its interpolation kernels. All 120 frame
hashes match the reference in this run. [Stack sample counts](profile.json)

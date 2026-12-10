# VP8 SIMD loop filtering on FATE and Xiph

[VP8 decoder](../../../vp8.md) · [Video reports](../../reports-video.md) ·
[Previous alpha measurements and Xiph input recipes](../2026-12-10-vp8-luma-alpha/README.md)

The loop filter evaluates eight edge samples in 16-bit SIMD lanes. It
preserves the simple and normal filter thresholds, high edge variance masks,
signed saturation and asymmetric rounding. Horizontal edges load adjacent
samples directly. On x86, vertical edges use the same 8×8 byte transpose
as the H.264 filter. The scalar path handles unsupported hardware and
partial groups. [RFC 6386 loop filtering](https://www.rfc-editor.org/rfc/rfc6386.html#section-15) ·
[libvpx filter reference](https://github.com/webmproject/libvpx/blob/v1.13.1/vp8/common/loopfilter_filters.c)

The direct filter tests cover both orientations, macroblock and internal
edges, simple and normal filtering, clipping, and partial groups. The VP8,
WebP, Matroska and H.264 selection passes 1,650 tests. All 37 VP8 tests pass
with hardware intrinsics disabled.

All 844 visible VP8 pictures and 136 H.264 pictures across 20 original
FATE inputs match their prior frame hashes, presentation clocks and
FFmpeg native samples. The H.264 inputs cover MOV, 4:4:4 MP4 and fragmented
MP4. [Original FATE files](https://fate-suite.ffmpeg.org/) ·
[Per-input verification](fate-verification.jsonl)

## Paired native builds

Three alternating fresh-process pairs use logical CPUs 2 and 4 on an Intel
Core i5-12450H. Both Linux x64 .NET 11 Native AOT builds decode to EOF and
produce identical hashes, PTS and durations across the 1,953 shown pictures.
The cases use the original FATE WebM and IVF inputs and the same two Xiph
alpha inputs as the previous report. Values are process medians.

| Input | `60a4840e` CPU / elapsed / peak RSS | `8a9476fa` CPU / elapsed / peak RSS | CPU change | CPU ranges before / after |
| --- | ---: | ---: | ---: | ---: |
| FATE alpha, 320×213 | 0.165 s / 0.155 s / 21.8 MB | 0.127 s / 0.118 s / 21.9 MB | -22.8% | 0.165–0.165 / 0.125–0.136 s |
| Xiph alpha, 720p50 | 3.307 s / 3.299 s / 42.6 MB | 1.883 s / 1.873 s / 42.5 MB | -43.1% | 3.276–3.360 / 1.866–1.888 s |
| Xiph alpha, 1080p50 | 9.035 s / 9.029 s / 67.6 MB | 4.746 s / 4.739 s / 67.2 MB | -47.5% | 8.893–9.054 / 4.745–4.786 s |
| FATE DASH, 640×360 | 2.607 s / 2.552 s / 29.0 MB | 1.400 s / 1.345 s / 28.7 MB | -46.3% | 2.551–2.676 / 1.368–1.408 s |
| FATE DASH, 320×240 | 1.091 s / 1.060 s / 27.3 MB | 0.603 s / 0.558 s / 27.1 MB | -44.8% | 1.084–1.116 / 0.601–0.631 s |
| FATE Sintel, 854×480 | 0.090 s / 0.092 s / 22.7 MB | 0.059 s / 0.058 s / 23.5 MB | -35.0% | 0.089–0.093 / 0.058–0.059 s |

| Input | Before managed allocations / live buffer at output | After managed allocations / live buffer at output |
| --- | ---: | ---: |
| FATE alpha, 320×213 | 3.68 MB / 0.96 MB | 3.68 MB / 0.96 MB |
| Xiph alpha, 720p50 | 34.99 MB / 15.78 MB | 35.06 MB / 15.78 MB |
| Xiph alpha, 1080p50 | 67.02 MB / 31.52 MB | 66.99 MB / 31.52 MB |
| FATE DASH, 640×360 | 9.50 MB / 1.71 MB | 9.55 MB / 1.71 MB |
| FATE DASH, 320×240 | 7.20 MB / 0.53 MB | 7.20 MB / 0.53 MB |
| FATE Sintel, 854×480 | 4.48 MB / 3.15 MB | 5.56 MB / 3.15 MB |

[Allocation measurements](allocation-measurements.jsonl)

## FFmpeg comparison

FFmpeg 6.1.1 permits two libvpx decode threads and uses one rawvideo output
thread. All native samples and PTS match. The FATE alpha WebM duration
rounding and the IVF inputs with unspecified durations retain the behavior
recorded in the previous checks.

| Input | Pictures / native bytes | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / FFmpeg CPU |
| --- | ---: | ---: | ---: | ---: |
| FATE alpha, 320×213 | 120 / 20,467,200 | 0.119 s / 0.121 s / 57.6 MB | 0.125 s / 0.115 s / 21.8 MB | 1.05× |
| Xiph alpha, 720p50 | 100 / 230,400,000 | 1.097 s / 0.767 s / 98.3 MB | 1.899 s / 1.891 s / 42.6 MB | 1.73× |
| Xiph alpha, 1080p50 | 100 / 518,400,000 | 2.455 s / 1.662 s / 154.5 MB | 4.775 s / 4.770 s / 66.8 MB | 1.94× |
| FATE DASH, 640×360 | 812 / 280,627,200 | 1.064 s / 0.821 s / 59.4 MB | 1.390 s / 1.340 s / 28.7 MB | 1.31× |
| FATE DASH, 320×240 | 812 / 93,542,400 | 0.430 s / 0.313 s / 56.9 MB | 0.589 s / 0.549 s / 27.3 MB | 1.37× |
| FATE Sintel, 854×480 | 9 / 5,533,920 | 0.069 s / 0.063 s / 61.2 MB | 0.060 s / 0.059 s / 23.5 MB | 0.86× |

[Process measurements](measurements.jsonl) · [Output validation](validation.jsonl) ·
[Commands and fingerprints](metadata.json) · [Build identities](builds.json)

## One logical CPU

These runs restrict both decoders to logical CPU 2 and set one libvpx decode
thread. Three pairs match all 100 native picture hashes, PTS and durations
per input. These inputs each contain two seconds of 50 fps video.

| Input | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / FFmpeg CPU |
| --- | ---: | ---: | ---: |
| Xiph alpha, 720p50 | 1.133 s / 1.134 s / 98.2 MB | 1.948 s / 1.949 s / 39.3 MB | 1.72× |
| Xiph alpha, 1080p50 | 2.639 s / 2.640 s / 154.9 MB | 5.309 s / 5.310 s / 60.4 MB | 2.01× |

[Measurements](one-core-measurements.jsonl) · [Output validation](one-core-validation.jsonl) ·
[Commands and fingerprints](one-core-metadata.json)

## CPU profile

Three additional processes per build decode the 720p alpha input on logical
CPU 0. The process sampling interval is nominally 2,503 µs. All six outputs
are byte-identical.

| Sample location | Before | After |
| --- | ---: | ---: |
| Inter prediction | 1,119 | 1,075 |
| Loop filter | 2,276 | 287 |
| Residual reconstruction | 138 | 120 |
| Coefficient token parsing | 183 | 149 |
| All sampled locations | 4,497 | 2,483 |

[Native leaf samples](profile.json)

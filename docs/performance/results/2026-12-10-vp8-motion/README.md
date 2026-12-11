# VP8 sub-pixel prediction on FATE and Xiph

[VP8 decoder](../../../vp8.md) · [Video reports](../../reports-video.md) ·
[Previous alpha measurements and Xiph input recipes](../2026-12-10-vp8-luma-alpha/README.md)

The sub-pixel predictor filters four adjacent samples with 32-bit SIMD
lanes. Each axis with an integer phase uses the original samples directly.
Fractional phases retain the VP8 rounding and clipping at each pass. The
predictor reads an interior row directly and extends a short row of samples
at a picture edge. It uses two, four or six taps according to the version
and phase. The same horizontal and vertical arithmetic has a scalar path.
[RFC 6386 sub-pixel interpolation](https://www.rfc-editor.org/rfc/rfc6386.html#section-18.3) ·
[libvpx filter reference](https://github.com/webmproject/libvpx/blob/v1.13.1/vp8/common/filter.c)

The phase tests compare 20,480 predictions against a two-pass scalar
reference across all 64 phase pairs, all four VP8 versions and interior and
clamped edge positions. The VP8, WebP and Matroska selection passes 201
tests. All 31 VP8 tests pass with hardware intrinsics disabled.

All 844 visible pictures and PTS in the 17 original
`vp8-test-vectors-r1` IVF inputs match libvpx, and the two Mediana builds
produce identical framehash outputs. The suite also checks the original
Sintel reference sign-bias sample. It has ten coded and nine shown pictures.
[Original FATE files](https://fate-suite.ffmpeg.org/) ·
[Per-input IVF results](fate-ivf-validation.jsonl)

## Paired native builds

Three alternating fresh-process pairs use logical CPUs 2 and 4 on an Intel
Core i5-12450H. Both Linux x64 .NET 11 Native AOT builds decode to EOF and
produce identical hashes, PTS and durations across the 1,953 shown pictures.
The cases use the original FATE WebM and IVF inputs and the same two Xiph
alpha inputs as the previous report. Values are process medians.

| Input | `1f2d9e25` CPU / elapsed / peak RSS | `60a4840e` CPU / elapsed / peak RSS | CPU change | CPU ranges before / after |
| --- | ---: | ---: | ---: | ---: |
| FATE alpha, 320×213 | 0.210 s / 0.207 s / 21.9 MB | 0.163 s / 0.154 s / 22.2 MB | -22.2% | 0.208–0.236 / 0.159–0.186 s |
| Xiph alpha, 720p50 | 5.076 s / 5.068 s / 42.7 MB | 3.476 s / 3.468 s / 42.6 MB | -31.5% | 5.060–5.089 / 3.337–3.612 s |
| Xiph alpha, 1080p50 | 13.735 s / 13.727 s / 67.6 MB | 8.848 s / 8.842 s / 67.8 MB | -35.6% | 13.679–13.966 / 8.838–8.929 s |
| FATE DASH, 640×360 | 3.351 s / 3.295 s / 28.4 MB | 2.648 s / 2.605 s / 28.8 MB | -21.0% | 3.305–3.439 / 2.597–2.820 s |
| FATE DASH, 320×240 | 1.397 s / 1.443 s / 27.7 MB | 1.143 s / 1.092 s / 26.9 MB | -18.2% | 1.339–1.498 / 1.098–1.211 s |
| FATE Sintel, 854×480 | 0.113 s / 0.113 s / 22.7 MB | 0.100 s / 0.100 s / 23.3 MB | -11.1% | 0.107–0.120 / 0.088–0.104 s |

| Input | Before managed allocations / live buffer at output | After managed allocations / live buffer at output |
| --- | ---: | ---: |
| FATE alpha, 320×213 | 4.06 MB / 0.96 MB | 4.09 MB / 0.96 MB |
| Xiph alpha, 720p50 | 34.96 MB / 15.78 MB | 35.05 MB / 15.78 MB |
| Xiph alpha, 1080p50 | 66.95 MB / 31.52 MB | 66.94 MB / 31.52 MB |
| FATE DASH, 640×360 | 9.43 MB / 1.71 MB | 9.49 MB / 1.71 MB |
| FATE DASH, 320×240 | 7.21 MB / 0.53 MB | 7.21 MB / 0.53 MB |
| FATE Sintel, 854×480 | 4.49 MB / 3.15 MB | 5.56 MB / 3.15 MB |

[Allocation measurements](allocation-measurements.jsonl)

## FFmpeg comparison

FFmpeg 6.1.1 permits two libvpx decode threads and uses one rawvideo output
thread. All native samples and PTS match. The FATE alpha WebM duration
rounding and the IVF inputs with unspecified durations retain the behavior
recorded in the previous checks.

| Input | Pictures / native bytes | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / FFmpeg CPU |
| --- | ---: | ---: | ---: | ---: |
| FATE alpha, 320×213 | 120 / 20,467,200 | 0.124 s / 0.099 s / 57.9 MB | 0.164 s / 0.154 s / 22.0 MB | 1.32× |
| Xiph alpha, 720p50 | 100 / 230,400,000 | 1.126 s / 0.759 s / 98.1 MB | 3.457 s / 3.446 s / 42.9 MB | 3.07× |
| Xiph alpha, 1080p50 | 100 / 518,400,000 | 2.469 s / 1.725 s / 154.6 MB | 8.969 s / 8.961 s / 67.0 MB | 3.63× |
| FATE DASH, 640×360 | 812 / 280,627,200 | 1.143 s / 0.855 s / 59.3 MB | 2.696 s / 2.694 s / 29.1 MB | 2.36× |
| FATE DASH, 320×240 | 812 / 93,542,400 | 0.439 s / 0.312 s / 57.2 MB | 1.101 s / 1.165 s / 27.0 MB | 2.51× |
| FATE Sintel, 854×480 | 9 / 5,533,920 | 0.077 s / 0.070 s / 61.4 MB | 0.091 s / 0.090 s / 23.5 MB | 1.18× |

[Process measurements](measurements.jsonl) · [Output validation](validation.jsonl) ·
[Commands and fingerprints](metadata.json) · [Build identities](builds.json)

## One logical CPU

An additional three fresh-process pairs use logical CPU 2, with one libvpx
decode thread and one rawvideo output thread. Both processes remain pinned
to that CPU. The runner requires identical native samples, PTS and durations.

| Xiph input | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / FFmpeg CPU |
| --- | ---: | ---: | ---: |
| 720p50 alpha | 1.143 s / 1.144 s / 98.0 MB | 3.494 s / 3.585 s / 39.1 MB | 3.06× |
| 1080p50 alpha | 2.540 s / 2.612 s / 154.6 MB | 9.507 s / 9.532 s / 67.1 MB | 3.74× |

[Process measurements](one-core-measurements.jsonl) · [Frame validation](one-core-validation.jsonl) ·
[Commands and fingerprints](one-core-metadata.json)

## CPU profile

Three additional processes per build decode the 720p alpha input on logical
CPU 0. The process sampling interval is nominally 2,503 µs. All six outputs
are byte-identical.

| Sample location | Before | After |
| --- | ---: | ---: |
| Inter prediction | 3,161 | 1,033 |
| Loop filter | 2,108 | 2,161 |
| Residual reconstruction | 161 | 106 |
| Coefficient token parsing | 161 | 150 |
| All sampled locations | 6,398 | 4,241 |

[Native leaf samples](profile.json)

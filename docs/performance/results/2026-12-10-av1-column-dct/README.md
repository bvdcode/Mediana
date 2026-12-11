# AV1 four-column inverse DCT

[AV1 reports](../../reports-av1.md) · [Earlier sparse residual measurements](../2026-12-10-av1-sparse-residual/README.md) ·
[The 4K AVIF input and color settings](../2026-12-10-avif-fate/README.md)

The vertical DCT uses four adjacent columns as SIMD lanes for all legal DCT
sizes on SSE4.1 and Arm AdvSimd. Each lane evaluates the existing butterfly
stages, clamps and rounding independently. The post-row clip limits the
column inputs to 16 or 18 signed bits, so the Q12 rotation products and sums
fit in 32-bit lanes. Scalar and vector operations share the DCT stage
ordering. Other transform types use the ordinary column path.
[AV1 inverse transform](https://aomediacodec.github.io/av1-spec/#inverse-transform-process) ·
[AOMedia vectorized inverse transforms](https://aomedia.googlesource.com/aom/+/refs/tags/v3.8.2/av1/common/x86/av1_inv_txfm_avx2.c)

## Before and after

Three alternating fresh-process pairs use logical CPUs 2 and 4 of an
Intel Core i5-12450H. Both builds use Linux x64 .NET 11 Native AOT. Video
decodes to native frame hashes and presentation clocks. AVIF decodes to
full source-color RGBA8. All 864 video frames and clocks and both complete
RGBA8 outputs are identical between Mediana builds. The table lists medians
and the range of CPU times across the three repetitions.

| Input | `250eaaac` CPU / elapsed / peak RSS | `1c49a47f` CPU / elapsed / peak RSS | CPU change | CPU ranges before / after |
| --- | ---: | ---: | ---: | ---: |
| UVG Bosphorus, 1080p Main | 10.161 s / 10.238 s / 68.6 MB | 9.672 s / 9.706 s / 68.7 MB | -4.8% | 8.931–14.034 s / 8.641–15.053 s |
| Xiph Foreman, CIF Main | 3.188 s / 3.173 s / 24.5 MB | 2.818 s / 2.801 s / 24.4 MB | -11.6% | 2.849–4.440 s / 2.811–4.219 s |
| Motion sequence, 960×540 Main 10 | 2.072 s / 2.063 s / 42.2 MB | 2.004 s / 2.004 s / 39.7 MB | -3.3% | 2.060–2.594 s / 1.996–2.443 s |
| Xiph Hearthstone, 720p High RGB | 10.301 s / 10.286 s / 91.0 MB | 9.652 s / 9.637 s / 90.7 MB | -6.3% | 10.107–10.772 s / 9.582–10.420 s |
| UVG Bosphorus AVIF, 4K 10-bit, nearest | 0.619 s / 0.618 s / 69.7 MB | 0.526 s / 0.526 s / 69.9 MB | -14.9% | 0.612–0.655 s / 0.522–0.533 s |
| UVG Bosphorus AVIF, 4K 10-bit, bilinear | 0.705 s / 0.704 s / 70.0 MB | 0.599 s / 0.600 s / 70.0 MB | -15.1% | 0.688–0.711 s / 0.587–0.694 s |

The first 1080p Bosphorus pair takes more CPU for both builds than the other
two pairs. The optimized process uses 7.3% more CPU in that first pair.

## Independent decoders

The same series alternates the before/after and external reference pairs.
FFmpeg 6.1.1 uses libdav1d with two decode threads and one rawvideo output
thread. libavif 1.4.2 uses dav1d with a two-thread allowance and its scalar
source-color conversion. All process metrics are medians.

| Input | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / reference CPU | Decoded output |
| --- | ---: | ---: | ---: | --- |
| UVG Bosphorus, 1080p Main | 1.975 s / 1.273 s / 137.0 MB | 8.965 s / 8.959 s / 68.6 MB | 4.54× | All 120 native frame hashes, PTS and durations match |
| Xiph Foreman, CIF Main | 0.490 s / 0.327 s / 58.6 MB | 2.933 s / 2.927 s / 23.2 MB | 5.99× | All 300 native frame hashes, PTS and durations match |
| Motion sequence, 960×540 Main 10 | 0.980 s / 0.693 s / 94.3 MB | 2.041 s / 2.032 s / 42.3 MB | 2.08× | All 144 native frame hashes, PTS and durations match |
| Xiph Hearthstone, 720p High RGB | 5.576 s / 4.705 s / 166.1 MB | 9.844 s / 9.825 s / 90.8 MB | 1.77× | All 300 native frame hashes, PTS and durations match |
| UVG Bosphorus AVIF, 4K 10-bit, nearest | 0.122 s / 0.113 s / 95.7 MB | 0.525 s / 0.525 s / 69.7 MB | 4.30× | RGBA8 maximum error 1, RMSE 0.0061 |
| UVG Bosphorus AVIF, 4K 10-bit, bilinear | 0.211 s / 0.202 s / 95.6 MB | 0.594 s / 0.594 s / 70.0 MB | 2.81× | RGBA8 maximum error 1, RMSE 0.2283 |

[Process measurements](measurements.jsonl) · [Output comparisons](validation.jsonl) ·
[Commands and source fingerprints](metadata.json) · [Build identities](builds.json)

## CPU profile

Three fresh processes per build decode the 4K AVIF with nearest chroma on
logical CPU 0. The Native AOT leaf sample interval is nominally 2,503 µs.
All six runs emit byte-identical RGBA8. The inverse transform accounts for
755 of 1,424 samples before the change and
514 of 1,195 afterward. [Profile counts](profile.json)

## Corpus checks

All 613 AV1 tests pass with hardware intrinsics enabled and disabled,
including independent inverse transform vectors at eight, ten and twelve
bits. All 499 shown pictures on 54 Argon streams match their packaged
digests. All 337 decoded pictures and PTS on the 17 FATE AV1 IVF inputs
match FFmpeg. The seven FATE AVIF inputs retain byte-identical Mediana RGBA
under nearest and bilinear filtering.

[Argon checks](argon-regression.jsonl) · [Argon metadata](argon-regression.metadata.json) ·
[FATE IVF checks](fate-validation.jsonl) · [FATE IVF metadata](fate-metadata.json) ·
[FATE AVIF checks](avif-verification.jsonl)

# AV1 inverse transforms bounded by coded rows

[AV1 reports](../../reports-av1.md) · [Earlier column SIMD measurements](../2026-12-10-av1-column-dct/README.md) ·
[The 4K AVIF input and color settings](../2026-12-10-avif-fate/README.md)

A scan prefix ending at the signalled end-of-block determines the last
possibly nonzero coefficient row. The inverse transform skips the
guaranteed-zero suffix. A vertical DCT with only one populated row evaluates
the DC term once for each column and copies the resulting row. All other
vertical passes retain the existing DCT, ADST or identity kernel. The
implementation uses the existing scan tables and applies to every transform
geometry.
[AV1 inverse transform](https://aomediacodec.github.io/av1-spec/#inverse-transform-process) ·
[AOMedia vectorized inverse transforms](https://aomedia.googlesource.com/aom/+/refs/tags/v3.8.2/av1/common/x86/av1_inv_txfm_avx2.c)

## Before and after

Three alternating fresh-process pairs use logical CPUs 2 and 4 of an
Intel Core i5-12450H. Both builds use Linux x64 .NET 11 Native AOT. Video
decodes to native frame hashes and presentation clocks. AVIF decodes to
full source-color RGBA8. All 864 video frames and clocks and both complete
RGBA8 outputs are identical between Mediana builds. The table lists medians
and the range of CPU times across the three repetitions.

| Input | `1c49a47f` CPU / elapsed / peak RSS | `acc71d6f` CPU / elapsed / peak RSS | CPU change | CPU ranges before / after |
| --- | ---: | ---: | ---: | ---: |
| UVG Bosphorus, 1080p Main | 9.231 s / 9.224 s / 68.6 MB | 8.328 s / 8.320 s / 68.6 MB | -9.8% | 8.761–9.554 s / 8.143–8.623 s |
| Xiph Foreman, CIF Main | 3.135 s / 3.131 s / 24.6 MB | 2.909 s / 2.890 s / 24.6 MB | -7.2% | 3.075–3.244 s / 2.741–3.047 s |
| Motion sequence, 960×540 Main 10 | 2.170 s / 2.276 s / 42.1 MB | 2.297 s / 2.286 s / 42.3 MB | +5.9% | 2.141–2.285 s / 2.059–2.299 s |
| Xiph Hearthstone, 720p High RGB | 10.669 s / 10.657 s / 90.7 MB | 10.438 s / 10.601 s / 90.8 MB | -2.2% | 10.178–11.016 s / 9.698–10.569 s |
| UVG Bosphorus AVIF, 4K 10-bit, nearest | 0.617 s / 0.617 s / 69.9 MB | 0.542 s / 0.542 s / 69.9 MB | -12.2% | 0.561–0.688 s / 0.436–0.554 s |
| UVG Bosphorus AVIF, 4K 10-bit, bilinear | 0.694 s / 0.694 s / 69.9 MB | 0.531 s / 0.531 s / 70.0 MB | -23.6% | 0.687–0.764 s / 0.525–0.536 s |

## Independent decoders

The same series alternates the before/after and external reference pairs.
FFmpeg 6.1.1 uses libdav1d with two decode threads and one rawvideo output
thread. libavif 1.4.2 uses dav1d with a two-thread allowance and its scalar
source-color conversion. All process metrics are medians.

| Input | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / reference CPU | Decoded output |
| --- | ---: | ---: | ---: | --- |
| UVG Bosphorus, 1080p Main | 1.918 s / 1.178 s / 137.0 MB | 8.221 s / 8.214 s / 68.6 MB | 4.29× | All 120 native frame hashes, PTS and durations match |
| Xiph Foreman, CIF Main | 0.572 s / 0.349 s / 58.7 MB | 2.825 s / 2.809 s / 24.8 MB | 4.93× | All 300 native frame hashes, PTS and durations match |
| Motion sequence, 960×540 Main 10 | 1.001 s / 0.698 s / 93.8 MB | 2.281 s / 2.271 s / 42.3 MB | 2.28× | All 144 native frame hashes, PTS and durations match |
| Xiph Hearthstone, 720p High RGB | 5.932 s / 4.866 s / 166.0 MB | 10.274 s / 10.254 s / 98.0 MB | 1.73× | All 300 native frame hashes, PTS and durations match |
| UVG Bosphorus AVIF, 4K 10-bit, nearest | 0.134 s / 0.126 s / 95.6 MB | 0.472 s / 0.472 s / 69.9 MB | 3.52× | RGBA8 maximum error 1, RMSE 0.0061 |
| UVG Bosphorus AVIF, 4K 10-bit, bilinear | 0.225 s / 0.213 s / 95.6 MB | 0.603 s / 0.603 s / 70.0 MB | 2.68× | RGBA8 maximum error 1, RMSE 0.2283 |

[Process measurements](measurements.jsonl) · [Output comparisons](validation.jsonl) ·
[Commands and source fingerprints](metadata.json) · [Build identities](builds.json)

## CPU profile

Three fresh processes per build decode the 4K AVIF with nearest chroma on
logical CPU 1. The Native AOT leaf sample interval is nominally 2,503 µs.
All six runs emit byte-identical RGBA8. The inverse transform accounts for
506 of 1,088 samples before the change and
189 of 758 afterward. [Profile counts](profile.json)

## Corpus checks

All 617 AV1 tests pass with hardware intrinsics enabled and disabled,
including independent inverse transform vectors at eight, ten and twelve
bits. All 499 shown pictures on 54 Argon streams match their packaged
digests. All 337 decoded pictures and PTS on the 17 FATE AV1 IVF inputs
match FFmpeg. The seven FATE AVIF inputs retain byte-identical Mediana RGBA
under nearest and bilinear filtering.

[Argon checks](argon-regression.jsonl) · [Argon metadata](argon-regression.metadata.json) ·
[FATE IVF checks](fate-validation.jsonl) · [FATE IVF metadata](fate-metadata.json) ·
[FATE AVIF checks](avif-verification.jsonl)

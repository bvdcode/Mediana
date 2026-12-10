# VP9 luma-only alpha reconstruction

[VP9 decoding](../../../vp9.md) · [VP8 and VP9 performance](../../video-vpx.md) ·
[VP9 loop filter and reconstruction specification](https://storage.googleapis.com/downloads.webmproject.org/docs/vp9/vp9-bitstream-specification-v0.7-20170222-draft.pdf) ·
[FFmpeg libvpx alpha-plane mapping](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/libvpxdec.c)

The auxiliary decoder reconstructs and retains only its luma samples.
It decodes chroma symbols and coefficients, validates their dequantized
range and retains their entropy contexts. The total coefficient result
across all three planes determines the shared block skip state for
luma loop filtering. The published alpha plane uses the filtered luma.

All 97 VP9 tests pass with hardware intrinsics enabled and disabled.
The added test feeds a genuine color access unit as the alpha payload
and compares the fourth plane with a separate full reconstruction of
the same twelve pictures with varying chroma.
Both builds also match 2,028 frame hashes and clocks on 226 original
FATE inputs, including the WebM carrying HDR10+ packet metadata.

## Before and after

Three alternating fresh-process pairs pin both Linux x64 .NET 11
Native AOT builds to logical CPU 2 of an Intel Core i5-12450H.
All 920 native frame hashes, PTS and durations match. The runs
include two existing [Xiph alpha sources](../2026-12-10-vp9-alpha/README.md),
a six-second Xiph alpha source and two opaque controls.
[Six-second input recipe and fingerprint](xiph-input.json)

| Input | `520fb8bf` CPU / elapsed / peak RSS | `8391f718` CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| Xiph Park Joy / Old Town Cross, alpha 720p50 | 4.849 s / 4.850 s / 48.1 MB | 4.561 s / 4.599 s / 45.2 MB | -6.0% |
| Xiph Crowd Run / Ducks Take Off, alpha 1080p50 | 13.843 s / 13.844 s / 86.2 MB | 12.825 s / 12.826 s / 80.0 MB | -7.4% |
| Xiph Ducks Take Off / Park Run, alpha 720p50, six seconds | 22.958 s / 22.960 s / 58.6 MB | 21.491 s / 21.492 s / 51.9 MB | -6.4% |
| Xiph Foreman, opaque CIF 8-bit 4:4:4 | 1.113 s / 1.113 s / 22.7 MB | 1.090 s / 1.091 s / 22.9 MB | -2.0% |
| UVG Bosphorus, opaque 1080p 10-bit 4:2:0 | 5.567 s / 5.568 s / 58.2 MB | 5.571 s / 5.571 s / 64.1 MB | +0.1% |

| Input | Before managed allocation / live buffers at frame output | After managed allocation / live buffers at frame output |
| --- | ---: | ---: |
| Xiph Park Joy / Old Town Cross, alpha 720p50 | 43.59 MB / 27.31 MB | 38.34 MB / 24.16 MB |
| Xiph Crowd Run / Ducks Take Off, alpha 1080p50 | 99.39 MB / 54.57 MB | 87.60 MB / 48.28 MB |
| Xiph Ducks Take Off / Park Run, alpha 720p50, six seconds | 61.32 MB / 27.37 MB | 48.28 MB / 24.23 MB |
| Xiph Foreman, opaque CIF 8-bit 4:4:4 | 5.30 MB / 2.16 MB | 5.36 MB / 2.16 MB |
| UVG Bosphorus, opaque 1080p 10-bit 4:2:0 | 51.79 MB / 33.58 MB | 60.15 MB / 33.58 MB |

[Process measurements](paired-measurements.jsonl) · [Validation](paired-validation.jsonl) ·
[Allocation counters](allocations.jsonl) · [Commands](paired-metadata.json) ·
[Build identities](builds.json) · [Per-input FATE verification](fate-verification.jsonl)

## Opaque 10-bit memory control

Five additional fresh-process pairs repeat Bosphorus Profile 2 with the
same CPU affinity and validate all hashes and clocks. Medians and ranges
track process peak RSS and total managed allocations. The measured live
media buffers at frame output are identical in all ten runs.
The initial peak RSS increase on this input falls within the range of
individual runs. The additional series has a 0.4 MB difference in medians
and retains the higher occasional peak on the newer build.

| Build | Peak RSS, median (range) | Managed allocation, median (range) | Live buffers at frame output |
| --- | ---: | ---: | ---: |
| `520fb8bf` | 58.20 MB (57.80–58.33) | 51.79 MB (51.77–51.79) | 33.58 MB |
| `8391f718` | 57.80 MB (57.67–64.75) | 51.79 MB (51.73–60.21) | 33.58 MB |

[Process measurements](memory-control-measurements.jsonl) ·
[Validation](memory-control-validation.jsonl) · [Commands](memory-control-metadata.json)

## FFmpeg on one logical CPU

FFmpeg 6.1.1 uses one decode thread and one rawvideo output thread.
libvpx-vp9 decodes alpha tracks. The native VP9 decoder reads the opaque
controls. The three alpha inputs match native YUVA, PTS and durations.
The opaque outputs match all YUV hashes and exhibit the previously
measured [WebM clock rounding](../2026-12-10-vp9-interpolation/clocks.jsonl).

| Input | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / FFmpeg CPU |
| --- | ---: | ---: | ---: | ---: |
| Xiph Park Joy / Old Town Cross, alpha 720p50 | 100 | 1.846 s / 1.847 s / 75.8 MB | 4.525 s / 4.544 s / 45.0 MB | 2.45× |
| Xiph Crowd Run / Ducks Take Off, alpha 1080p50 | 100 | 4.782 s / 4.783 s / 101.1 MB | 12.728 s / 12.729 s / 79.8 MB | 2.66× |
| Xiph Ducks Take Off / Park Run, alpha 720p50, six seconds | 300 | 8.083 s / 8.084 s / 74.9 MB | 21.385 s / 21.387 s / 52.2 MB | 2.65× |
| Xiph Foreman, opaque CIF 8-bit 4:4:4 | 300 | 0.480 s / 0.481 s / 57.8 MB | 1.149 s / 1.149 s / 22.9 MB | 2.39× |
| UVG Bosphorus, opaque 1080p 10-bit 4:2:0 | 120 | 3.221 s / 3.222 s / 141.0 MB | 5.568 s / 5.568 s / 57.7 MB | 1.73× |

[Process measurements](reference-measurements.jsonl) · [Validation](reference-validation.jsonl) ·
[Commands and input fingerprints](reference-metadata.json)

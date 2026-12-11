# AV1 row-based Wiener restoration

[AV1 reports](../../reports-av1.md) · [Deblocking comparison](../2026-12-10-av1-filter-traversal/README.md)

The horizontal pass selects the pre-filter boundary or reconstructed row
once per convolution row. It extends the source at the horizontal picture
edges before applying the taps. Both passes add the samples at symmetric
offsets before multiplying by their shared coefficient. The original
intermediate rounding, clipping, and output precision are preserved.
[AV1 Wiener filter process](https://aomediacodec.github.io/av1-spec/#wiener-filter-process)

## Whole-video comparison

Three fresh-process triplets use logical CPU 2 on an Intel Core i5-12450H.
The order rotates among .NET 11 Linux x64 Native AOT builds and FFmpeg 6.1.1
with libdav1d 1.4.1. FFmpeg uses one decoder thread and one output thread.
Both Mediana builds produce byte-identical framehash files for each input.
All 1,464 native frame hashes, presentation timestamps and frame
durations match FFmpeg. Entries show median CPU seconds, elapsed seconds
and peak RSS in decimal MB.

| Input | Frames | Mediana `92747281` | Mediana `5071bfe2` | FFmpeg / libdav1d | Mediana CPU change |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Xiph Netflix Dinner Scene, 720p30 Main 10 | 600 | 12.155 / 12.155 / 62.1 | 10.995 / 11.001 / 61.7 | 6.735 / 6.761 / 108.5 | -9.5% |
| UVG Bosphorus, 1080p Main | 120 | 7.275 / 7.276 / 55.7 | 7.235 / 7.236 / 62.5 | 1.923 / 1.924 / 114.8 | -0.5% |
| Xiph Foreman, CIF Main | 300 | 2.506 / 2.507 / 23.5 | 2.485 / 2.485 / 23.5 | 0.495 / 0.496 / 58.5 | -0.8% |
| Motion sequence, 960×540 Main 10 | 144 | 1.881 / 1.881 / 40.1 | 1.848 / 1.849 / 37.7 | 1.030 / 1.031 / 84.1 | -1.7% |
| Xiph Hearthstone, 720p High RGB | 300 | 8.133 / 8.217 / 83.9 | 8.164 / 8.168 / 83.4 | 6.406 / 6.407 / 166.6 | +0.4% |

[Reference measurements](measurements.jsonl) · [Before and after measurements](before-after-measurements.jsonl) ·
[Full-output validation](validation.jsonl) · [Commands, inputs and build fingerprints](metadata.json)

## Combined effect on sustained Main 10 decoding

A separate set of three alternating process triplets tests both changes
against the earlier build on the same 600-picture Netflix Dinner Scene MP4.
Native frame hashes, presentation clocks and durations match in all runs.

| Decoder | Median CPU s / elapsed s / peak RSS MB |
| --- | ---: |
| Mediana before both changes `463c4d03` | 14.857 / 14.861 / 61.7 |
| Mediana with both changes `5071bfe2` | 10.923 / 10.952 / 57.1 |
| FFmpeg / libdav1d | 6.528 / 6.529 / 108.2 |

Mediana CPU changed by -26.5% in this series. [Commands and build fingerprints](combined-metadata.json)

## Regression verification

All 641 tests pass both with hardware intrinsics enabled and disabled.
Independent AV1 restoration vectors cover Wiener and self-guided filters
at eight, ten and twelve bits. The 337 native frame hashes and
presentation times on 17 FATE IVF decodes match FFmpeg. IVF frame durations
remain unavailable in these comparisons. [FATE verification](fate-validation.jsonl) · [FATE inputs and commands](fate-metadata.json)

For source preparation, process pinning and the native checks, use the
[deblocking comparison](../2026-12-10-av1-filter-traversal/README.md) and
this report's [command manifest](metadata.json).

# AV1 deblocking edge traversal and sample reads

[AV1 reports](../../reports-av1.md) · [Earlier deblocking measurements](../2026-12-10-av1-deblocking/README.md) ·
[Netflix Dinner Scene source preparation](../2026-12-10-av1-main10-dinner-scene/README.md)

Deblocking walks visible edge coordinates in each plane. The pass computes
sample stride, metadata stride, the starting level and limit scaling once.
Transform and skipped block boundaries are tested before loading neighboring
metadata. The filter first checks the nearest four samples on each line.
It reads the remaining taps only when the boundary and interior tests
allow a longer filter. Filter selection, rounding and pass order follow the
[AV1 loop filter process](https://aomediacodec.github.io/av1-spec/#loop-filter-process).

## Whole-video comparison

Three fresh-process triplets use logical CPU 2 on an Intel Core i5-12450H.
The order rotates among the two .NET 11 Native AOT Linux x64 builds and
FFmpeg 6.1.1 with libdav1d 1.4.1. FFmpeg uses one decoder thread and one
output thread. Both Mediana builds produce byte-identical framehash files
for each input. All 1,464 displayed frame hashes, presentation
timestamps and durations match FFmpeg. Entries show median CPU seconds,
elapsed seconds and peak RSS in decimal MB.

| Input | Frames | Mediana `463c4d03` | Mediana `92747281` | FFmpeg / libdav1d | Mediana CPU change |
| --- | ---: | ---: | ---: | ---: | ---: |
| Xiph Netflix Dinner Scene, 720p30 Main 10 | 600 | 12.706 / 12.708 / 62.8 | 11.011 / 11.011 / 59.2 | 5.834 / 5.835 / 108.5 | -13.3% |
| UVG Bosphorus, 1080p Main | 120 | 8.192 / 8.192 / 55.8 | 6.867 / 6.868 / 56.0 | 1.819 / 1.820 / 115.1 | -16.2% |
| Xiph Foreman, CIF Main | 300 | 2.574 / 2.575 / 23.2 | 2.405 / 2.405 / 22.9 | 0.454 / 0.455 / 58.2 | -6.6% |
| Motion sequence, 960×540 Main 10 | 144 | 2.221 / 2.221 / 37.9 | 1.838 / 1.838 / 38.3 | 0.993 / 0.994 / 83.7 | -17.3% |
| Xiph Hearthstone, 720p High RGB | 300 | 10.109 / 10.215 / 83.9 | 7.646 / 7.663 / 83.9 | 6.086 / 6.087 / 166.3 | -24.4% |

[Reference measurements](measurements.jsonl) · [Before and after measurements](before-after-measurements.jsonl) ·
[Full-output validation](validation.jsonl) · [Commands, inputs and build fingerprints](metadata.json)

## CPU samples and corpus verification

Two additional complete Netflix Dinner Scene decodes per build sample the
executable on logical CPU 2 at a nominal process interval of 2,503 µs.
All four output files match. Deblocking symbols account for
2,561 of 9,858 leaf samples before the change and
1,069 of 9,214 afterward. [Profile counts](profile.json)

All 641 AV1 tests pass with hardware intrinsics enabled and disabled. The
independent deblocking vectors cover both directions, all filter extents and
8-, 10- and 12-bit input. The Native AOT build matches Argon's packaged
native digests on 90 selected inputs and 2,219 shown pictures,
including 12 Stress inputs per profile. All 337 native frame hashes and
presentation times on 17 FATE IVF inputs also match FFmpeg. FATE IVF frame
durations remain unavailable in these comparisons.

[Argon verification](argon-regression.jsonl) · [Argon input selection](argon-regression.metadata.json) ·
[FATE verification](fate-validation.jsonl) · [FATE inputs and commands](fate-metadata.json)

## Reproduction

Build `Mediana.OperationComparison` for Linux x64 with .NET 11 Native AOT
at both revisions. The [manifest](metadata.json) records the input SHA-256,
exact commands and process order. On the same core, run the earlier and
current `video-corpus INPUT OUTPUT 0` commands and the single-threaded
FFmpeg command. Time them as separate processes, then compare every
native frame hash and presentation clock outside timing. Use the source
preparation linked above for Netflix Dinner Scene and the
[AV1 coded-row report](../2026-12-10-av1-coded-rows/README.md) for the other inputs.

# AV1 compound subpixel prediction in rows

[AV1 reports](../../reports-av1.md) · [Deblocking measurements](../2026-12-10-av1-deblocking/README.md)

The subpixel convolution selects the compound mode once per row. It stores
the first interpolated reference at compound precision. Constant-weight
blends widen eight signed or offset-encoded intermediate samples, apply
the weights and round before clipping and narrowing. The row tail uses
scalar arithmetic with the same precision. Masked blends use the requested
luma or chroma mask weights.
[AV1 block inter prediction](https://aomediacodec.github.io/av1-spec/#block-inter-prediction-process)

## Mediana before and after

Three alternating fresh-process pairs use two physical performance cores,
logical CPUs 2 and 4 on an Intel Core i5-12450H. Both executables use Linux
x64 .NET 11 Native AOT. Each operation reads the MP4 to EOF and writes
native frame hashes with presentation timestamps and durations.
All 864 frames and their clocks match in every pair. Values are medians.

| Input | Earlier CPU / elapsed / peak RSS | Optimized CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| UVG Bosphorus, 120 frames at 1080p | 12.211 s / 12.203 s / 68.4 MB | 10.748 s / 10.748 s / 68.7 MB | −12.0% |
| Xiph Foreman, 300 CIF frames | 3.400 s / 3.388 s / 24.8 MB | 3.464 s / 3.455 s / 24.6 MB | +1.9% |
| Motion sequence, 144 frames at 960×540, 10-bit | 2.685 s / 2.723 s / 42.2 MB | 2.610 s / 2.794 s / 42.1 MB | −2.8% |
| Xiph Hearthstone, 300 frames at 720p, High RGB | 13.447 s / 13.458 s / 90.8 MB | 12.941 s / 12.929 s / 90.7 MB | −3.8% |

The CPU ranges overlap on the last three inputs. All 610 AV1 tests pass
with hardware intrinsics enabled and disabled. The mixed-width regression
covers rounding, clipping and writes across the vector and scalar lanes
at eight, ten and twelve bits.
[Measurements](before-after-measurements.jsonl) · [Frame checks](before-after-validation.jsonl) ·
[Commands and binary identities](before-after-metadata.json)

The same optimized build matches the Argon digests for 499 shown pictures
on all 54 rechecked streams, comprising all 37 regular low-overhead streams, all seven
profile-switching streams and the ten formerly differing Core streams.
[Argon checks](argon-regression.jsonl) · [Run metadata](argon-regression.metadata.json)

## Optimized Mediana and FFmpeg

Three further alternating pairs use the same affinity and native frame-hash
output. FFmpeg 6.1.1 uses libdav1d with two decoder threads and one output
thread. Frame hashes and clocks match for all 864 frames in every pair.

| Input | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / reference CPU |
| --- | ---: | ---: | ---: |
| UVG Bosphorus | 2.092 s / 1.308 s / 137.1 MB | 10.452 s / 10.445 s / 68.4 MB | 5.00× |
| Xiph Foreman | 0.587 s / 0.356 s / 58.5 MB | 3.368 s / 3.553 s / 24.6 MB | 5.74× |
| Motion sequence | 1.059 s / 0.749 s / 93.8 MB | 2.607 s / 2.597 s / 40.1 MB | 2.46× |
| Xiph Hearthstone High RGB | 6.245 s / 5.059 s / 166.1 MB | 12.414 s / 12.396 s / 90.7 MB | 1.99× |

[Measurements](measurements.jsonl) · [Frame checks](validation.jsonl) ·
[Commands and input fingerprints](metadata.json)

## CPU profile

Two additional Bosphorus runs per build collect executable leaf samples
on logical CPU 0 at a nominal 2,503 µs process CPU interval. Every run
writes identical frame hashes and clocks for all 120 frames. The motion
convolution and compound blend symbols account for 1,693 of 9,773 samples
before the change and 629 of 8,674 afterward.
[Profile counts](profile.json)

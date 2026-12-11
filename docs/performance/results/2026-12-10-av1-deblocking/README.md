# AV1 deblocking with rolling sums

[AV1 reports](../../reports-av1.md) · [Prior AV1 interpolation measurements](../2026-12-06-av1-interpolation/README.md)

The flat-edge filter maintains the sum of its clamped sample window as it
moves across an edge. Each output adds the extra weight of its center taps.
The filter retains the rounding for each extent and writes directly from
the original sample snapshot. [AV1 wide filter specification](https://aomediacodec.github.io/av1-spec/#wide-filter-process)

## Mediana before and after

Three alternating fresh-process pairs use two physical efficiency cores,
logical CPUs 9 and 10 on an Intel Core i5-12450H. Both executables use Linux
x64 .NET 11 Native AOT. Each command decodes the MP4 to EOF and writes
native frame hashes. All 564 frames and their presentation timestamps and
durations match in every pair. Values are medians.

| Input | Earlier CPU / elapsed / peak RSS | Optimized CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| UVG Bosphorus, 120 frames at 1080p | 21.826 s / 21.833 s / 62.3 MB | 19.483 s / 19.473 s / 65.4 MB | −10.7% |
| Xiph Foreman, 300 CIF frames | 5.222 s / 5.572 s / 24.8 MB | 5.092 s / 5.071 s / 23.2 MB | −2.5% |
| Motion sequence, 144 frames at 960×540, 10-bit | 5.250 s / 5.246 s / 40.5 MB | 4.097 s / 4.085 s / 40.4 MB | −22.0% |

All 607 AV1 tests pass, including independent native deblocking vectors
at eight, ten and twelve bits.
[Before and after measurements](before-after-measurements.jsonl) ·
[Frame verification](before-after-validation.jsonl) ·
[Commands and binary identities](before-after-metadata.json)

## Optimized Mediana and FFmpeg

Three further pairs use the same CPU affinity, input files and frame-hash
output. FFmpeg 6.1.1 uses libdav1d with two decoder threads and one output
thread. The complete frame hashes and clocks match in every pair.

| Input | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / reference CPU |
| --- | ---: | ---: | ---: |
| UVG Bosphorus | 3.309 s / 1.870 s / 137.2 MB | 18.775 s / 18.769 s / 68.7 MB | 5.67× |
| Xiph Foreman | 0.812 s / 0.467 s / 58.8 MB | 5.037 s / 5.035 s / 23.3 MB | 6.21× |
| Motion sequence | 1.607 s / 1.132 s / 93.8 MB | 4.045 s / 4.036 s / 39.6 MB | 2.52× |

[Measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Commands and input fingerprints](metadata.json)

## CPU profile

Two additional runs per build on logical CPU 5 sample the executable leaf
symbol on a nominal 2,503 µs process CPU timer. All four runs write the same
120 Bosphorus frame hashes and clocks. The deblocking kernels account for
1,786 of 10,366 samples before the change and 848 of 9,337 after it.
[CPU samples and binary fingerprints](profile.json)

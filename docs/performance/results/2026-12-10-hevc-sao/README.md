# HEVC sample adaptive offset filtering

[HEVC decoding](../../../hevc-decoding.md) · [Previous Crowd Run comparison](../2026-12-10-hevc-short-interpolation/README.md)

SAO processes contiguous samples with vector band selection, edge
classification and saturated offsets. The decoder checks slice and tile
crossings at CTB boundaries and evaluates diagonal corner samples separately.
Pictures that signal PCM loop-filter bypass or transquant bypass preserve
protected four-luma-sample cells. Filter reads use the original deblocked
rows even when adjacent output samples have already been updated.
[ITU-T H.265 §8.7.3](https://www.itu.int/rec/T-REC-H.265)

## Before and after

Three alternating fresh-process pairs compare .NET 11 Linux x64 Native AOT
builds on logical CPUs 2 and 4 of an Intel Core i5-12450H. Each process reads
a warm MP4 to EOF and writes SHA-256 hashes of the native frames to NVMe.
Every one of the 878 frame hashes, presentation timestamps and durations
matches in every pair. The PCM comparison verifies the native samples of
the Main 10 ITU input with SAO enabled.

The baseline is `d03f34c2` and the updated decoder is `e84a0f4e`.
Values are medians.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| DSLICE A, 1080p | 1.366 s / 1.368 s / 49.0 MB | 1.220 s / 1.218 s / 48.8 MB | -10.7% |
| DSLICE B with WPP, 1080p | 1.361 s / 1.357 s / 49.8 MB | 1.241 s / 1.238 s / 46.5 MB | -8.8% |
| DSLICE C with tiles, 1080p | 1.340 s / 1.339 s / 48.5 MB | 1.238 s / 1.238 s / 49.3 MB | -7.6% |
| Foreman Main, CIF | 0.894 s / 0.879 s / 23.5 MB | 0.644 s / 0.633 s / 23.3 MB | -28.0% |
| Foreman Main 10, CIF | 0.888 s / 0.874 s / 25.3 MB | 0.658 s / 0.647 s / 26.2 MB | -25.9% |
| Xiph Crowd Run Main 10, 1080p50 | 9.059 s / 9.113 s / 80.1 MB | 6.807 s / 6.801 s / 86.5 MB | -24.9% |
| ITU Main 10 PCM | 0.033 s / 0.034 s / 19.1 MB | 0.031 s / 0.030 s / 19.1 MB | -6.0% |

Crowd Run uses 24.9% less CPU with a 6.4 MB increase in median peak RSS.
The PCM vector is short and includes process startup.

[Process measurements](before-after-measurements.jsonl) ·
[Frame verification](before-after-validation.jsonl) ·
[Commands and build hashes](before-after-metadata.json)

## FFmpeg comparison

Three alternating pairs use FFmpeg 6.1.1 with two HEVC decoder threads
and one output thread. All 878 picture hashes and presentation clocks agree
in every repetition.

| Input | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| DSLICE A, 1080p | 0.771 s / 0.539 s / 136.7 MB | 1.231 s / 1.227 s / 45.9 MB |
| DSLICE B with WPP, 1080p | 0.766 s / 0.570 s / 136.7 MB | 1.223 s / 1.221 s / 49.8 MB |
| DSLICE C with tiles, 1080p | 0.755 s / 0.564 s / 137.0 MB | 1.230 s / 1.228 s / 45.6 MB |
| Foreman Main, CIF | 0.321 s / 0.226 s / 69.1 MB | 0.619 s / 0.614 s / 23.2 MB |
| Foreman Main 10, CIF | 0.465 s / 0.349 s / 72.4 MB | 0.659 s / 0.643 s / 25.3 MB |
| Xiph Crowd Run Main 10, 1080p50 | 3.857 s / 2.533 s / 191.5 MB | 6.742 s / 6.735 s / 86.1 MB |
| ITU Main 10 PCM | 0.053 s / 0.053 s / 74.2 MB | 0.031 s / 0.031 s / 19.1 MB |

On Crowd Run, Mediana uses 1.75× the CPU time, 2.66× the elapsed time and
45% of the peak RSS of FFmpeg.

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Input hashes and decode commands](metadata.json)

## FATE coverage

All 298 native pictures from the nine Main vectors in the FATE `SAO_*` group
match the original FFmpeg output and both Mediana builds. The
[ITU remux procedure](../2026-12-06-hevc-itu/README.md#input-preparation) produces
identical FFmpeg YUV output from the elementary streams and MP4s. The official
ITU digests for seven vectors cover 178 pictures and also match. The remaining
FATE SAO vector uses 12-bit 4:4:4 range extensions, which the current decoder
does not support. [Sample checks and source hashes](sao-coverage.jsonl)

## Crowd Run CPU profile

Two separate launches per build use `ITIMER_PROF` at a nominal 2,503 μs
interval. Executable instruction pointers are resolved against the Native
AOT ELF symbols. SAO and picture-filter boundary functions account for
1,799 of 7,134 profile samples before the change and 134 of 5,396 after it.
Both builds produced identical Crowd Run frame hashes and clocks during
profiling. [Profile counts](profile.json)

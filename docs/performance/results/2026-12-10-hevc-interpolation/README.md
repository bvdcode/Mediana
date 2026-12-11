# HEVC motion interpolation

[HEVC decoding](../../../hevc-decoding.md) · [Video comparisons](../../video.md#hevc-decode-itu-dependent-main)

The three [ITU DSLICE inputs](../2026-12-10-hevc-dependent/README.md)
exercise 50 Main 8-bit 1080p pictures each. The [Foreman inputs](../2026-12-06-hevc-corpus/README.md)
exercise 300 Main or Main 10 pictures each at 352×288. Every operation
decodes a complete MP4 and writes native frame SHA-256 checksums.

## Decoder profile

The executable instruction pointers from an `ITIMER_PROF` CPU timer were
resolved against the corresponding Native AOT ELF symbols. The timer used
a nominal 2,503 μs interval, with two fresh launches per ITU input on the
same CPU affinity as the timed comparisons. Profiling ran separately from
timing. [Profile counts](profile.json)

The baseline spent 2,511 of 5,180 samples in fractional prediction and its
filter. The filter loaded and broadcast each coefficient inside the vector
loop. Expanding a source row clamped each pixel coordinate independently.
The new path sets up four-tap and eight-tap vector coefficients before each
row's filter loop, reads the verified range with vector loads and extends
the two ends of each row in spans. Horizontal-only filtering writes directly
to the output. Tap values and shifts follow the existing decoding arithmetic.
The filter, row expansion and prediction account for 1,381 of 4,233 samples
after the change. Filter observations fall from 1,546 to 840.

## Before and after

Five alternating fresh-process pairs use Linux x64 .NET 11 Native AOT
builds `38f31442` and `219d1c58` on logical CPUs 2 and 4 of an Intel
Core i5-12450H. The warm filesystem cache and NVMe checksum destination
are common to both builds. The validator compares native pixel hashes,
presentation timestamps and durations for all 750 pictures in each pair.

All 750 pictures and their clocks match between builds in every repetition.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| DSLICE A, 1080p | 2.183 s / 2.184 s / 49.5 MB | 1.648 s / 1.648 s / 48.9 MB | -24.5% |
| DSLICE B with WPP, 1080p | 2.200 s / 2.197 s / 49.5 MB | 1.658 s / 1.669 s / 49.7 MB | -24.7% |
| DSLICE C with tiles, 1080p | 2.233 s / 2.235 s / 48.8 MB | 1.578 s / 1.578 s / 46.1 MB | -29.3% |
| Foreman Main, CIF | 1.147 s / 1.131 s / 23.6 MB | 1.018 s / 1.004 s / 23.6 MB | -11.3% |
| Foreman Main 10, CIF | 1.045 s / 1.025 s / 26.0 MB | 0.971 s / 0.956 s / 26.0 MB | -7.0% |

[Process measurements](before-after-measurements.jsonl) ·
[Picture verification](before-after-validation.jsonl) ·
[Commands, inputs and build hash](before-after-metadata.json)

## FFmpeg comparison

Three alternating pairs per input use FFmpeg 6.1.1 with two HEVC decoder
threads and one output thread. All 750 native picture hashes and clocks
match in every repetition. These are medians from this separate series.

| Input | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| DSLICE A, 1080p | 0.934 s / 0.621 s / 137.2 MB | 1.806 s / 1.805 s / 48.4 MB |
| DSLICE B with WPP, 1080p | 0.883 s / 0.651 s / 137.2 MB | 1.956 s / 1.969 s / 49.3 MB |
| DSLICE C with tiles, 1080p | 0.871 s / 0.619 s / 137.1 MB | 1.704 s / 1.703 s / 46.1 MB |
| Foreman Main, CIF | 0.385 s / 0.314 s / 69.9 MB | 1.139 s / 1.132 s / 23.3 MB |
| Foreman Main 10, CIF | 0.524 s / 0.357 s / 72.9 MB | 1.102 s / 1.097 s / 26.6 MB |

Mediana uses 1.93–2.22× FFmpeg CPU time and 2.75–3.02× elapsed time
on the 1080p inputs, with 34–36% of its peak RSS.

[Process measurements](measurements.jsonl) · [Picture verification](validation.jsonl) ·
[Commands and input hashes](metadata.json)

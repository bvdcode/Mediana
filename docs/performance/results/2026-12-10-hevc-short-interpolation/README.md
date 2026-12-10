# HEVC interpolation sample storage

[HEVC decoding](../../../hevc-decoding.md) · [Previous interpolation profile](../2026-12-10-hevc-interpolation/README.md)

The first pass of HEVC interpolation stores signed 16-bit samples. Filter
accumulation and the final predictions use signed 32-bit values. The
Main 10 half-sample filter has a positive tap sum of 88. Its positive first
pass reaches at most `(88 × 1023) >> 2 = 22506`. A two-dimensional Main 10
prediction can exceed 32767, as covered by the interpolation tests.

The filter reads interior Main 8 rows directly with unsigned byte by signed
byte pairwise products on SSSE3. Vertical-only Main 10 filtering can also
read the interior reference plane directly. At the picture boundaries,
the decoder extends rows into its signed 16-bit working buffer. The motion
worker requests 41,998 bytes for predictions and interpolation working
storage, down from 51,228 bytes with a 32-bit buffer.

## Inputs

The [ITU DSLICE and Foreman inputs](../2026-12-10-hevc-interpolation/README.md)
cover Main and Main 10 at CIF and 1080p. Xiph Crowd Run adds 120 Main 10
pictures at 1920×1080, 50 fps. The [Xiph source](https://media.xiph.org/video/derf/y4m/crowd_run_1080p50.y4m)
has SHA-256 `e056e01fc13906dd9a84f5cc686a36888436379476577965a0866821caaf55c8`.
FFmpeg 6.1.1 with libx265 3.5 prepares the Main 10 input as follows.

```sh
taskset -c 2,4 ffmpeg -nostdin -v error -xerror -filter_threads 1 -threads 2 \
  -i crowd_run_1080p50.y4m -an -frames:v 120 -pix_fmt yuv420p10le \
  -c:v libx265 -preset veryfast -profile:v main10 -crf 24 \
  -x265-params 'pools=2:frame-threads=1:log-level=error:keyint=60:min-keyint=60:scenecut=0' \
  -tag:v hvc1 crowd-run-main10.mp4
```

The prepared MP4 is 7,179,980 bytes and has SHA-256
`5376e0473b1d81aad50e5653a276f9c631ca71d904725c7ab610e6e2f09b48c0`.
The measurements use the MP4 as the decode input. Main 10 encoding remains
a separate planned workload in the [encoding table](../../video-encoding.md#hevc-encode-main10).

## Before and after

Three alternating fresh-process pairs compare .NET 11 Linux x64 Native AOT
builds `219d1c58` and `d03f34c2` on logical CPUs 2 and 4 of an Intel Core
i5-12450H. Each command reads a warm MP4 to EOF and writes SHA-256 hashes of
the native frames on NVMe. All 870 picture hashes, presentation timestamps
and frame durations match in every repetition. Values are medians.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| DSLICE A, 1080p | 1.552 s / 1.559 s / 52.3 MB | 1.356 s / 1.353 s / 48.5 MB | -12.7% |
| DSLICE B with WPP, 1080p | 1.570 s / 1.567 s / 46.7 MB | 1.415 s / 1.411 s / 49.8 MB | -9.9% |
| DSLICE C with tiles, 1080p | 1.568 s / 1.565 s / 49.4 MB | 1.349 s / 1.347 s / 45.5 MB | -14.0% |
| Foreman Main, CIF | 0.935 s / 0.970 s / 23.3 MB | 0.925 s / 0.920 s / 23.5 MB | -1.1% |
| Foreman Main 10, CIF | 0.897 s / 0.885 s / 24.9 MB | 0.870 s / 0.866 s / 24.1 MB | -3.0% |
| Xiph Crowd Run Main 10, 1080p50 | 9.238 s / 9.232 s / 86.2 MB | 8.983 s / 8.976 s / 84.4 MB | -2.8% |

[Process measurements](before-after-measurements.jsonl) ·
[Frame verification](before-after-validation.jsonl) ·
[Commands and build hashes](before-after-metadata.json)

## FFmpeg comparison

Three alternating pairs use FFmpeg 6.1.1 with two HEVC decoder threads
and one output thread. All 870 picture hashes and presentation clocks match
in every repetition.

| Input | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| DSLICE A, 1080p | 0.769 s / 0.499 s / 137.4 MB | 1.338 s / 1.335 s / 48.5 MB |
| DSLICE B with WPP, 1080p | 0.755 s / 0.492 s / 137.4 MB | 1.368 s / 1.367 s / 46.4 MB |
| DSLICE C with tiles, 1080p | 0.763 s / 0.532 s / 137.5 MB | 1.366 s / 1.363 s / 48.8 MB |
| Foreman Main, CIF | 0.316 s / 0.246 s / 69.9 MB | 0.886 s / 0.865 s / 23.3 MB |
| Foreman Main 10, CIF | 0.457 s / 0.332 s / 72.6 MB | 0.873 s / 0.861 s / 25.8 MB |
| Xiph Crowd Run Main 10, 1080p50 | 3.851 s / 2.255 s / 191.2 MB | 9.039 s / 9.040 s / 79.4 MB |

On the three 1080p Main inputs, Mediana uses 1.74–1.81× FFmpeg CPU time,
2.56–2.78× elapsed time and 34–35% of its peak RSS. On Crowd Run Main 10
it uses 2.35× CPU time, 4.01× elapsed time and 42% of peak RSS.

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Input hashes and decode commands](metadata.json)

## Decoder profile

Separate process CPU timer profiles use one launch per build for DSLICE A
and Crowd Run. The nominal sample interval is 2,503 μs. Instruction pointers
are resolved against the Native AOT ELF symbols.

| Input | Before interpolation samples / total | After interpolation samples / total |
| --- | ---: | ---: |
| DSLICE A | 191 / 614 | 124 / 564 |
| Crowd Run Main 10 | 569 / 3,627 | 551 / 3,604 |

On Crowd Run, SAO plane filtering, SAO offset selection and filter-boundary
checks account for 898 of 3,604 samples after the change. [Profile counts](profile.json)

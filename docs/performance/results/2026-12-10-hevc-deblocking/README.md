# HEVC deblocking and motion-field reads

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Baseline FATE compatibility measurements](../2026-12-10-hevc-fate-legacy/README.md)

Chroma deblocking depends on boundary strength two, which requires an intra
block on either side of the edge. Cb and Cr now share this check, the slice
and tile boundary decision, the mean luma QP and the bypass-side checks.
Each component retains its own chroma QP offset and sample values. The luma
filter skips writes when both sides use bypass or the curvature test rejects
the edge. Motion-field reads use shifts for the four- and sixteen-sample
grids. Temporal compaction samples the source rows directly at the same
sixteen-sample positions as before.
[ITU-T H.265 §§8.7.2.4–8.7.2.5](https://www.itu.int/rec/T-REC-H.265)

## CPU profile

The process CPU timer uses a nominal 2,503 μs sample interval and resolves
instruction pointers against Native AOT ELF symbols. Each revision is
profiled twice on AMP and once on Crowd Run. Profiling runs separately
from timing and retains the same native frame hashes and container clocks
where present.

| Input | Build | Samples | Deblocking and boundary strength | Motion field | Interpolation |
| --- | --- | ---: | ---: | ---: | ---: |
| FATE AMP, 2560×1600 | `01ab59e5` | 3,397 | 605 | 254 | 605 |
| FATE AMP, 2560×1600 | `6bd2876f` | 3,174 | 537 | 148 | 629 |
| Xiph Crowd Run, 1080p50 | `01ab59e5` | 2,734 | 272 | 84 | 576 |
| Xiph Crowd Run, 1080p50 | `6bd2876f` | 2,594 | 235 | 67 | 548 |

[Leaf sample counts and build hashes](profile.json)

## Verification

All 182 previously verified FATE HEVC files retain their matching native
output across 9,286 pictures. The two ITU 4:4:4 streams with mixed 8/12-bit
component precision also match their published digests. The HEVC test
suite passes all 187 tests.
[FATE checks](fate-verification.jsonl) · [Mixed-depth checks](mixed-depth-verification.jsonl)

## Paired complete decode

Three alternating fresh-process pairs compare Linux x64 .NET 11 Native AOT
builds on logical CPUs 2 and 4 of an Intel Core i5-12450H. Each input is
decoded to EOF and checked by native frame hash. MP4 presentation timestamps
and durations are also compared. The FATE Annex B inputs supply no container
timing. The FFmpeg 6.1.1 comparison uses the same affinity, two HEVC decoder
threads and one rawvideo output thread. Values are medians.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| FATE AMP, 2560×1600 | 4.234 s / 4.257 s / 88.2 MB | 3.961 s / 3.959 s / 87.9 MB | -6.5% |
| FATE Main 4:2:2 10 | 2.370 s / 2.367 s / 92.5 MB | 2.351 s / 2.348 s / 84.3 MB | -0.8% |
| Xiph Crowd Run Main 10, 1080p50 | 6.699 s / 6.693 s / 78.4 MB | 6.443 s / 6.435 s / 78.1 MB | -3.8% |
| Xiph Foreman Main, CIF | 0.622 s / 0.601 s / 23.7 MB | 0.611 s / 0.595 s / 23.7 MB | -1.8% |

[Before and after measurements](direct-measurements.jsonl) · [Frame verification](direct-validation.jsonl) · [Commands](direct-metadata.json)

## FFmpeg comparison

| Input | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| FATE AMP, 2560×1600 | 2.005 s / 1.191 s / 198.9 MB | 3.920 s / 3.917 s / 88.1 MB |
| FATE Main 4:2:2 10 | 1.412 s / 0.884 s / 210.7 MB | 2.368 s / 2.366 s / 92.3 MB |
| Xiph Crowd Run Main 10, 1080p50 | 3.815 s / 2.189 s / 191.1 MB | 6.479 s / 6.476 s / 74.8 MB |
| Xiph Foreman Main, CIF | 0.321 s / 0.231 s / 69.2 MB | 0.599 s / 0.579 s / 23.6 MB |

On AMP, Mediana uses 1.96× FFmpeg CPU time, 3.29× elapsed time and 44% of its
peak RSS. [FFmpeg comparisons](measurements.jsonl) · [Frame verification](validation.jsonl) · [Commands](metadata.json)

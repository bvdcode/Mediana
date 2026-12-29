# Theora residual SIMD optimization

This report compares Theora reconstruction before and after adding a Vector128 path for the general 8×8 residual block. Both variants use the same Native AOT comparison consumer, five fresh processes, two pinned logical CPUs, and complete framehash output.

| Workload | Baseline CPU / elapsed / peak RSS | Optimized CPU / elapsed / peak RSS | CPU Δ | Elapsed Δ | Peak RSS Δ |
| --- | ---: | ---: | ---: | ---: | ---: |
| 640×360 noise, 96 frames | 1.778 s / 1.862 s / 22.6 MiB | 1.630 s / 1.660 s / 22.3 MiB | −8.3% | −10.9% | −1.7% |
| 1280×720 natural video, 1,440 frames | 8.680 s / 9.026 s / 34.7 MiB | 8.614 s / 8.634 s / 35.1 MiB | −0.8% | −4.3% | +1.1% |

Every repetition produced byte-identical framehash output between the baseline and optimized variants. The frame hashes, timestamps and durations also match the FFmpeg reference in the corresponding [noise report](../2026-12-29-theora-noise/README.md) and [long-video report](../2026-12-25-theora-ogg/README.md). The optimization is therefore general to Theora residual reconstruction and does not depend on a single frame size. Raw process records are in [measurements.jsonl](measurements.jsonl), validation records are in [validation.jsonl](validation.jsonl), and input identity is in [metadata.json](metadata.json).

## Reproduction

Build the comparison consumer at the recorded revision and run `video-corpus` against each input. Run five fresh processes for each variant pinned to logical CPUs 2 and 4. Compare the complete framehash files, including the `1/24` time base, presentation timestamps and durations.

# Long VP8 and VP9 WebM decoding

This report measures two complete WebM workloads. Each input contains 1,440 1280×720 frames at 24 fps over 60 seconds. Mediana and FFmpeg 6.1.1 decoded the complete first video track to framehash records in five fresh processes pinned to logical CPUs 2 and 4.

| Codec | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | CPU Δ | Elapsed Δ | Peak RSS Δ |
| --- | ---: | ---: | ---: | ---: | ---: |
| VP8 | 6.046 s / 5.012 s / 68.0 MiB | 3.703 s / 3.325 s / 71.7 MiB | −38.7% | −33.7% | +2.9% |
| VP9 | 8.649 s / 5.098 s / 71.2 MiB | 12.796 s / 12.316 s / 71.0 MiB | +48.0% | +141.6% | −0.3% |

Every run produced 1,440 frames and every visible frame hash matched the FFmpeg output for both codecs. After normalizing time bases, the largest presentation-time difference was 0.960 microseconds and the largest duration difference was below one nanosecond. Raw process records are in [measurements.jsonl](measurements.jsonl), frame-level validation is in [validation.jsonl](validation.jsonl), and input identity is in [metadata.json](metadata.json).

VP8 is faster than the reference with a small memory increase. VP9 retains a substantial CPU and elapsed-time gap while keeping peak RSS essentially at parity.

## Reproduction

Build the Release comparison consumer and run `video-corpus` against each WebM input. Use the FFmpeg command recorded in [metadata.json](metadata.json), pin both processes to logical CPUs 2 and 4, and repeat each case five times. Compare the framehash rows after normalizing their time bases.

# VP9 noise decoding

This comparison adds a high-entropy 640×360 VP9 Profile 0 WebM to the video matrix. The input contains 96 frames at 24 fps. Five fresh Release JIT comparison processes per engine were pinned to logical CPUs 2 and 4.

| Codec | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | CPU Δ | Elapsed Δ | Peak RSS Δ |
| --- | ---: | ---: | ---: | ---: | ---: |
| VP9 Profile 0 | 1.038 s / 0.647 s / 55.7 MiB | 2.592 s / 2.267 s / 57.6 MiB | +149.7% | +250.7% | +3.2% |

All 96 frame hashes matched the FFmpeg output in every repetition. After normalizing time bases, the largest presentation-time difference was 0.063 microseconds and the largest duration difference was below one nanosecond. Raw records are in [measurements.jsonl](measurements.jsonl), validation is in [validation.jsonl](validation.jsonl), and input identity is in [metadata.json](metadata.json).

This content differs from the long natural VP9 workload. The same performance gap remains, while the peak memory difference is small.

## Reproduction

Build the Release comparison consumer and run `video-corpus` against `vp9-noise.webm`. Use the FFmpeg command in [metadata.json](metadata.json), pin both processes to logical CPUs 2 and 4, and repeat the case five times.

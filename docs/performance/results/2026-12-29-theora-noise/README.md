# Theora noise decoding

This comparison adds a high-entropy 640×360 Theora Ogg input to the video matrix. The input contains 96 frames at 24 fps. Five fresh Release JIT comparison processes per engine were pinned to logical CPUs 2 and 4.

| Codec | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | CPU Δ | Elapsed Δ | Peak RSS Δ |
| --- | ---: | ---: | ---: | ---: | ---: |
| Theora | 0.513 s / 0.385 s / 59.7 MiB | 2.020 s / 1.806 s / 55.2 MiB | +293.7% | +369.6% | −7.5% |

All 96 frame hashes matched the FFmpeg output in every repetition. Presentation timestamps and durations matched exactly. Raw records are in [measurements.jsonl](measurements.jsonl), validation is in [validation.jsonl](validation.jsonl), and input identity is in [metadata.json](metadata.json).

The noise workload exposes a substantially larger Theora CPU and elapsed-time gap than the long natural-video workload while retaining a lower peak RSS.

## Reproduction

Build the Release comparison consumer and run `video-corpus` against `theora-noise.ogv`. Use the FFmpeg command in [metadata.json](metadata.json), pin both processes to logical CPUs 2 and 4, and repeat the case five times.

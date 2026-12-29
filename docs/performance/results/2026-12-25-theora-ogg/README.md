# Long Theora Ogg decoding

This report measures the complete 60-second Theora Ogg input with 1,440 1280×720 frames at 24 fps. Mediana and FFmpeg 6.1.1 decoded the complete first video track to framehash records in five fresh processes pinned to logical CPUs 2 and 4.

| Codec | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | CPU Δ | Elapsed Δ | Peak RSS Δ |
| --- | ---: | ---: | ---: | ---: | ---: |
| Theora | 6.690 s / 5.078 s / 75.9 MiB | 8.118 s / 7.828 s / 66.6 MiB | +21.3% | +54.2% | −12.3% |

Every run produced 1,440 frames. The visible SHA-256 value for every frame matched the FFmpeg output. Both framehash files used the 1/24 clock, so all presentation timestamps and durations matched exactly. Raw process records are in [measurements.jsonl](measurements.jsonl), frame-level validation is in [validation.jsonl](validation.jsonl), and input identity is in [metadata.json](metadata.json).

Mediana remains slower in elapsed time while using less resident memory. This rerun replaces the older three-run JIT record with five fresh measurements at the current revision.

## Reproduction

Build the comparison consumer in Release and run `video-corpus` against the Ogg input. Use the FFmpeg command recorded in [metadata.json](metadata.json), pin both processes to logical CPUs 2 and 4, and repeat the case five times. Compare the framehash rows and their time bases.

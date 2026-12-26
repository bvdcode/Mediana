# Long MPEG-4 Visual AVI decoding

This report adds a long MPEG-4 Visual AVI workload to the video performance
matrix. The input contains 1,440 1280×720 frames at 24 fps, or 60 seconds of
video. Mediana and FFmpeg 6.1.1 decoded the complete first video track in fresh
processes pinned to logical CPUs 2 and 4. Three runs were collected for each
engine.

The input file is identified by SHA-256 in [metadata.json](metadata.json).
Mediana used the Native AOT comparison consumer from revision
`ded40ed960307270c0e82ca50c2d772260606bc2`. The reference used FFmpeg 6.1.1
with raw `yuv420p` output and one video worker thread.

| Codec | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | CPU Δ | Elapsed Δ | Peak RSS Δ |
| --- | ---: | ---: | ---: | ---: | ---: |
| MPEG-4 Visual | 8.948 s / 7.915 s / 76.8 MB | 5.061 s / 5.686 s / 33.9 MB | −43.4% | −28.2% | −55.8% |

All three processes decoded 1,440 frames successfully. Every frame hash differs
from FFmpeg. A full raw YUV comparison for repetition 1 measured 7,907,629
different bytes out of 1,990,656,000. The mean PSNR between the two decoded
outputs was 72.34 dB, with a minimum per-frame PSNR of 69.78 dB and maximum
per-frame MSE of 0.01. These values identify a reproducible reconstruction
difference that requires codec investigation before this workload can be
considered pixel-equivalent. The raw quality measurements are in
[quality.json](quality.json), with process records in
[measurements.jsonl](measurements.jsonl) and frame counts and hash comparisons
in [validation.jsonl](validation.jsonl).

## Reproduction

Build the Native AOT comparison consumer from the recorded revision and run
`video-corpus` against the AVI input. Use the FFmpeg command recorded in
[metadata.json](metadata.json), pin both processes to two logical CPUs, and
repeat the case three times. Compare framehash rows and the raw YUV output with
the PSNR filter.

# Long Theora Ogg decoding

This report adds a long Theora Ogg workload to the video performance matrix.
The input contains 1,440 1280×720 frames at 24 fps, or 60 seconds of video.
Mediana and FFmpeg 6.1.1 decoded the complete first video track to framehash
records in fresh processes pinned to logical CPUs 2 and 4. Three runs were
collected for each engine.

The input file is identified by SHA-256 in [metadata.json](metadata.json).
Mediana used the Native AOT comparison consumer from revision
`ded40ed960307270c0e82ca50c2d772260606bc2`. The reference used FFmpeg 6.1.1
with raw `yuv420p` output and one video worker thread. Process CPU time,
elapsed time and peak resident memory were recorded for the complete decode.

| Codec | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | CPU Δ | Elapsed Δ | Peak RSS Δ |
| --- | ---: | ---: | ---: | ---: | ---: |
| Theora | 8.205 s / 6.376 s / 78.8 MB | 9.525 s / 11.317 s / 35.0 MB | +16.1% | +77.5% | −55.6% |

Every run produced 1,440 frames. The visible SHA-256 value for every frame
matched the FFmpeg output. Both framehash files used the 1/24 clock, so all
presentation timestamps and durations matched exactly. Raw process records are
in [measurements.jsonl](measurements.jsonl), and frame-level validation is in
[validation.jsonl](validation.jsonl).

Theora retains a significant elapsed-time gap while using less resident memory.
The result is now a measured workload for future optimization work.

## Reproduction

Build the Native AOT comparison consumer from the recorded revision and run
`video-corpus` against the Ogg input. Use the FFmpeg command recorded in
[metadata.json](metadata.json), pin both processes to two logical CPUs, and
repeat the case three times. Compare the framehash rows and their time bases.

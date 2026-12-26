# Long VP8 and VP9 WebM decoding

This report adds long WebM workloads to the VP8 and VP9 performance matrix.
Each input contains 1,440 1280×720 frames at 24 fps, or 60 seconds of video.
Mediana and FFmpeg 6.1.1 decoded the complete first video track to framehash
records in fresh processes pinned to logical CPUs 2 and 4. Three runs were
collected for each engine and each codec.

The input files are identified by SHA-256 in [metadata.json](metadata.json).
Mediana used the Native AOT comparison consumer from revision
`ded40ed960307270c0e82ca50c2d772260606bc2`. The reference used FFmpeg 6.1.1
with raw `yuv420p` output and one video worker thread. Process CPU time,
elapsed time and peak resident memory were recorded for the complete decode.

| Codec | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | CPU Δ | Elapsed Δ | Peak RSS Δ |
| --- | ---: | ---: | ---: | ---: | ---: |
| VP8 | 7.632 s / 6.324 s / 71.5 MB | 3.923 s / 3.865 s / 35.7 MB | −48.6% | −38.9% | −50.2% |
| VP9 | 10.403 s / 6.826 s / 73.3 MB | 17.233 s / 17.696 s / 38.3 MB | +65.7% | +159.2% | −47.7% |

Every run produced 1,440 frames. The visible SHA-256 value for every frame
matched the FFmpeg output for both codecs. After converting the two framehash
time bases, the largest presentation-time difference was 0.96 microseconds and
the largest duration difference was below one nanosecond. Raw process records
are in [measurements.jsonl](measurements.jsonl), and frame-level validation is
in [validation.jsonl](validation.jsonl).

The VP8 result is faster and uses less resident memory than the FFmpeg reference.
The VP9 result exposes a substantial CPU and elapsed-time gap while retaining a
smaller memory footprint. VP9 remains an optimization target in the matrix.

## Reproduction

Build the Native AOT comparison consumer from the recorded revision and run
`video-corpus` against each WebM input. Use the FFmpeg command recorded in
[metadata.json](metadata.json), pin both processes to two logical CPUs, and
repeat each case three times. Compare the framehash rows after normalizing their
time bases. The framehash headers may use different clocks even when the visible
samples and presentation times agree.

# Grouped H.264 CAVLC decoding

December 2, 2026 · Intel Core i5-12450H · Ubuntu 24.04 x64 · .NET 11
Native AOT (x86-64-v3). The decoder reconstructs successive CAVLC skip
macroblocks together when their reference prediction stays unchanged.
Each cell shows control / grouped decoder medians from three pairs.

## Cold fMP4 HLS

Both builds process the first six seconds from an 18-second recording
on E cores 10 and 11. The fixture retains the original AVC packets and
uses stereo 48 kHz AAC prepared before timing. Both builds encode
Fast CABAC with B pictures at QP27.

| Output | Elapsed s | CPU s | Peak RSS MiB | Initialization and first fragment bytes |
| --- | ---: | ---: | ---: | ---: |
| 1280×720 | 1.89 / 1.82 | 3.45 / 3.41 | 92.12 / 93.50 | 1,560,625 |
| 960×540 | 1.71 / 1.65 | 3.08 / 2.94 | 77.75 / 78.00 | 1,024,932 |

The initialization and media bytes match across all timed runs. A
separate request sequence of 2, 0, 1 and 2 reproduces the ordered
control output in each resolution. FFmpeg independently decodes both
tracks on every request with strictly increasing DTS. Each fragment
contains 144 video frames and 281 or 283 AAC packets.

## Recorded and synthetic excerpts

Standalone decoding consumes every frame without hashing inside the
timed operation. Independent untimed validation compares every decoded
input frame with FFmpeg. The complete Fast CABAC transcodes use B
pictures and match each control transport byte-for-byte.

| Source | Operation | Elapsed s | CPU s | Peak RSS MiB |
| --- | --- | ---: | ---: | ---: |
| Recorded film | Decode | 4.27 / 3.97 | 4.31 / 3.97 | 40.88 / 43.50 |
| Recorded film | Transcode | 10.39 / 15.07 | 18.81 / 15.78 | 128.88 / 134.38 |
| Recorded scene join | Decode | 5.55 / 5.25 | 5.56 / 5.25 | 40.88 / 41.00 |
| Recorded scene join | Transcode | 7.83 / 7.93 | 14.67 / 14.58 | 130.00 / 128.12 |
| Portrait recording | Decode | 4.53 / 4.53 | 4.50 / 4.53 | 49.38 / 52.25 |
| Portrait recording | Transcode | 7.51 / 8.02 | 12.23 / 10.85 | 156.88 / 164.75 |
| Synthetic motion | Decode | 5.03 / 4.48 | 4.82 / 4.48 | 54.12 / 54.12 |
| Synthetic motion | Transcode | 6.74 / 6.35 | 12.69 / 11.95 | 249.00 / 230.75 |

The excerpt runs use P cores 2 and 4. Host CPU activity varies across
the transcode rounds. The individual timings retain the core counters
for evaluating those changes.

[HLS timings](measurements.jsonl) · [HLS output checks](validation.jsonl) ·
[Seek and repeat checks](seek-validation.jsonl) ·
[Excerpt timings](excerpts.jsonl) · [Excerpt output checks](excerpt-validation.jsonl) ·
[Build and workload settings](metadata.json)

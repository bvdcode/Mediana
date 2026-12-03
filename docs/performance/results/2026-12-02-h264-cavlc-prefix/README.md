# H.264 CAVLC prefix lookup in HLS

December 2, 2026 · Intel Core i5-12450H · Ubuntu 24.04 x64 · .NET 11
Native AOT (x86-64-v3). The candidate uses a bounded prefix lookup when
reading CAVLC syntax. Both builds use grouped skip reconstruction and the
same Fast CABAC encoder with B-picture deblocking at base QP27.

The input is an 18-second recording with original AVC and stereo 48 kHz
AAC prepared before timing. Each fresh process writes the initial
six-second fMP4 HLS fragment on P cores 2 and 4. The table gives
control / prefix lookup medians from three rotated pairs.

| Output | Elapsed s | CPU s | Peak RSS MiB | Initialization and first fragment bytes |
| --- | ---: | ---: | ---: | ---: |
| 1280×720 | 1.49 / 1.30 | 2.51 / 2.42 | 92.38 / 92.50 | 1,560,625 |
| 960×540 | 1.10 / 1.09 | 1.94 / 1.90 | 77.88 / 77.88 | 1,024,932 |

Initialization and media bytes match across both builds in every timed
run. Requests 2, 0, 1 and 2 reproduce the ordered output at each resolution.
FFmpeg independently decodes the video and AAC from each requested fragment
with strictly increasing DTS. Each fragment contains 144 video frames and
281 or 283 AAC packets.

## Decode and transcode excerpts

Both Native AOT builds use P cores 2 and 4. The standalone decoder counts
and releases each picture in the timed operation. Untimed per-picture
hashes match FFmpeg in both builds. The complete Fast CABAC transcodes
use B pictures and base QP25 and match the corresponding control MPEG-TS
byte for byte. The phone and synthetic clips use CABAC on input.

| Source | Operation | Elapsed s | CPU s | Peak RSS MiB |
| --- | --- | ---: | ---: | ---: |
| Recorded film, 865 pictures | Decode | 3.79 / 3.13 | 3.80 / 3.17 | 36.88 / 36.75 |
| Recorded film, 865 pictures | Transcode | 7.62 / 7.27 | 14.23 / 13.70 | 127.38 / 130.38 |
| Continuous 180-second chapter, 4,321 pictures | Decode | 26.93 / 26.70 | 26.29 / 25.70 | 37.50 / 37.38 |
| Continuous 180-second chapter, 4,321 pictures | Transcode | 43.19 / 48.59 | 81.63 / 79.53 | 139.62 / 146.12 |
| Recorded scene join, 913 pictures | Decode | 5.49 / 5.37 | 4.58 / 4.38 | 37.00 / 37.25 |
| Recorded scene join, 913 pictures | Transcode | 7.79 / 9.34 | 14.23 / 13.37 | 127.25 / 128.50 |
| Portrait recording, 180 pictures | Decode | 4.32 / 4.42 | 4.33 / 4.41 | 48.12 / 47.75 |
| Portrait recording, 180 pictures | Transcode | 5.67 / 5.39 | 9.47 / 9.54 | 158.25 / 160.75 |
| Synthetic motion, 432 pictures | Decode | 3.84 / 3.86 | 3.86 / 3.87 | 50.12 / 50.25 |
| Synthetic motion, 432 pictures | Transcode | 6.04 / 6.09 | 10.76 / 10.80 | 248.62 / 246.12 |

CPU decreases on the CAVLC sources. Elapsed time for the chapter and
scene join transcodes increases in these rounds. The individual records
include the cores’ activity counters.

[Excerpt timings](excerpts.jsonl) · [Decoded picture checks](excerpt-validation.jsonl)

[Timings](measurements.jsonl) · [Output checks](validation.jsonl) ·
[Seek and repeat checks](seek-validation.jsonl) · [Build and workload settings](metadata.json)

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

[Timings](measurements.jsonl) · [Output checks](validation.jsonl) ·
[Seek and repeat checks](seek-validation.jsonl) · [Build and workload settings](metadata.json)

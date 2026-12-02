# HLS without reconstructing non-reference H.264 B pictures

December 2, 2026 · Intel Core i5-12450H · Ubuntu 24.04 x64 · .NET 11
Native AOT (x86-64-v3). Both builds use Fast CABAC at base QP27 with
non-reference B pictures and the same AVC input decoder. The candidate
emits the same syntax and omits the B-picture pixel writes and inverse
transforms.

The 18-second input retains the original AVC packets and uses stereo
48 kHz AAC prepared before timing. Each fresh process writes the initial
six-second fMP4 fragment on E cores 8 and 9. The table shows medians from
three rotated control / candidate pairs.

| Output | Elapsed s | CPU s | Peak RSS MiB | Initialization and first fragment bytes |
| --- | ---: | ---: | ---: | ---: |
| 1280×720 | 1.60 / 1.47 | 2.91 / 2.65 | 92.00 / 92.25 | 1,560,625 |
| 960×540 | 1.25 / 1.27 | 2.31 / 2.34 | 77.62 / 77.88 | 1,024,932 |

All timed outputs match byte for byte. Requests 2, 0, 1 and 2 reproduce
the corresponding fragments from the ordered run. FFmpeg independently
decodes the video and AAC on every request with strictly increasing DTS
in each track. Each fragment contains 144 video frames and 281 or 283
AAC packets.

[Timings](measurements.jsonl) · [Output checks](validation.jsonl) ·
[Seek and repeat checks](seek-validation.jsonl) · [Build and workload settings](metadata.json)

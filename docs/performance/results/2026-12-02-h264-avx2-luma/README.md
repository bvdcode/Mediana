# H.264 AVX2 luma groups in HLS

December 2, 2026 · Intel Core i5-12450H · Ubuntu 24.04 x64 · .NET 11
Native AOT (x86-64-v3). The candidate transforms and quantizes four independent
4×4 luma residuals with AVX2. Both builds use the same CAVLC input decoder
and Fast CABAC encoder settings, including B pictures and base QP27.

The AVC packets are copied from an 18-second recording and the AAC track is
prepared as stereo 48 kHz before timing. Each fresh process writes the first
six-second fMP4 fragment on E cores 8 and 9. The table shows medians from
three rotated control / AVX2 pairs.

| Output | Elapsed s | CPU s | Peak RSS MiB | Initialization and first fragment bytes |
| --- | ---: | ---: | ---: | ---: |
| 1280×720 | 1.74 / 1.63 | 3.09 / 3.02 | 92.25 / 92.25 | 1,560,625 |
| 960×540 | 1.38 / 1.30 | 2.49 / 2.45 | 77.75 / 77.75 | 1,024,932 |

All timed outputs match byte for byte. Requests 2, 0, 1 and 2 reproduce
each corresponding fragment from the ordered run. FFmpeg independently
decodes the video and AAC for every request. DTS increases on both tracks.
Each fragment contains 144 video frames and 281 or 283 AAC packets.

[Timings](measurements.jsonl) · [Output checks](validation.jsonl) ·
[Seek and repeat checks](seek-validation.jsonl) · [Build and workload settings](metadata.json)

# H.264 chroma prediction in cold HLS

December 2, 2026 · Intel Core i5-12450H · Ubuntu 24.04 x64 · Mediana .NET
11 Native AOT (x86-64-v3) · FFmpeg 6.1.1 with libx264 `veryfast`.

Each fresh process read a six-second AVC/AAC MP4 interval and wrote the fMP4
initialization section and first segment to tmpfs. The Mediana builds differ
in their intra chroma analysis and DC prediction. The new selector reads
reconstructed chroma edges once and retains the original mode order on ties.
Both builds emitted identical init and segment hashes on every workload.

## Effect on the complete request

Values are medians of three observations per build, in **before / after**
order. Peak RSS is the process high-water mark.

| Source and output | Logical CPUs | Elapsed (s) | CPU (s) | Peak RSS (MiB) |
| --- | --- | ---: | ---: | ---: |
| Native phone, 1080×1920 at 30 fps | E 10, 11 | 7.220 / 7.094 | 13.39 / 13.07 | 143.38 / 151.38 |
| Synthetic, 1280×720 at 24 fps | E 10, 11 | 2.044 / 2.050 | 3.76 / 3.81 | 80.88 / 80.63 |
| Synthetic, 960×540 at 24 fps | E 10, 11 | 1.964 / 2.042 | 3.41 / 3.39 | 68.00 / 66.50 |
| Recording with cuts, 1920×1080 at 30 fps | E 10, 11 | 5.113 / 5.015 | 8.75 / 8.57 | 92.63 / 90.88 |
| Native phone, 1080×1920 at 30 fps | P 0, 6 | 6.924 / 6.637 | 12.06 / 11.38 | 179.38 / 157.38 |

The E-core phone pairs save 1.88–3.13% CPU with the same output. The elapsed
median improves 1.75%. The 960×540 elapsed median increases 3.98% with a
small decrease in CPU time. The P-core phone measurements encountered up
to 0.68 CPU-seconds of other work on the assigned cores during a single
request. The E-core phone measurements encountered at most 0.09 CPU-seconds.

Mediana used QP27 Fast CABAC with deblocking on the phone, allowing up to
60 encoder-held and queued video frames within a 320 MiB input memory budget.
FFmpeg used CRF23.08, two video encoder threads and `veryfast`. Both used a
two-second GOP and targeted 192 kbit/s stereo AAC. The synthetic and cut
controls used temporal quantization, QP34 at 1280×720, QP33 at 960×540 and
QP32 at native 1920×1080, with independent GOP buffering disabled.

## Phone against FFmpeg

Values are **Mediana / FFmpeg**. Each column gives the median of the same
three paired observations.

| Logical CPUs | Elapsed (s) | CPU (s) | Peak RSS (MiB) | AVC payload bytes |
| --- | ---: | ---: | ---: | ---: |
| E 10, 11 | 7.094 / 6.657 | 13.07 / 12.75 | 151.38 / 304.39 | 2,263,533 / 2,628,205 |
| P 0, 6 | 6.637 / 5.536 | 11.38 / 10.04 | 157.38 / 304.31 | 2,263,533 / 2,628,205 |

Independent FFmpeg readback verified 180 frames and 283 AAC packets in each
phone fragment. Source PSNR was 46.738562 / 46.555174 dB and SSIM was
0.984344 / 0.984460. Both tracks have strictly increasing decode timestamps.
Video presentation timestamps match the 30 fps source timeline after
normalizing the start. Initial audio/video separation was 21.333 / 21.016 ms.

Independent readback also verified six CFR and VFR fragments in the order
0/2/1/0. Each fragment matched the control hashes and the repeated segment
zero reproduced its cold output. The six contain 802 decoded pictures and
1,690 AAC packets in total, with at most 21.333 ms initial track separation.

## Widened comparison with scaling

The same production build encoded the same six-second phone interval at
720×1280 using QP29. FFmpeg used area scaling and x264 CRF23.21. Audio and
GOP settings remained the same. The three paired runs used P cores 0 and 6
and encountered at most 1.42 CPU-seconds of other work per request. The
elapsed ratio includes that contention.

| Elapsed (s) | CPU (s) | Peak RSS (MiB) | AVC payload bytes |
| ---: | ---: | ---: | ---: |
| 5.115 / 3.112 | 7.18 / 5.18 | 63.88 / 196.29 | 702,949 / 798,513 |

Values are **Mediana / FFmpeg**. The independent reference is the source
decoded and area-scaled to 720×1280. PSNR was 46.420742 / 46.433973 dB
and SSIM was 0.985276 / 0.985655. Mediana used 12.0% fewer AVC bytes.
Both outputs reproduced their exact fragment and initialization fingerprints
across the three runs and independently decoded all 180 pictures and 283
AAC packets. The decode timestamps increase within each track and both
normalized video presentation timelines exactly match 30 fps.

[Individual measurements](measurements.jsonl) · [Decoded output checks](validation.jsonl) ·
[Input hashes and settings](metadata.json) · [Earlier HLS portfolio](../2026-12-01-hls/README.md)

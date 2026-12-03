# H.264 B-picture deblocking in HLS

December 2, 2026 · Intel Core i5-12450H · Ubuntu 24.04 x64 · .NET 11
Native AOT (x86-64-v3). Both Mediana builds use grouped CAVLC source
decoding and Fast CABAC at base QP27 with one B picture between P anchors.
The current build signals the configured deblocking filter on B pictures.

Each row measures the first six-second fragment of the same 18-second
recording in a fresh process. The input retains the original AVC, with
48 kHz stereo AAC prepared before timing. Both processes are pinned to E
cores 10 and 11. Values are medians from three rotated pairs and show the
control / B-picture deblocking results.

| Output | Elapsed s | CPU s | Peak RSS MiB | Package bytes | PSNR dB | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1280×720 | 1.50 / 1.57 | 2.86 / 2.89 | 92.25 / 92.63 | 1,560,625 | 41.464 / 41.522 | .972217 / .972522 |
| 960×540 | 1.20 / 1.19 | 2.14 / 2.25 | 77.50 / 77.75 | 1,024,932 | 40.705 / 40.761 | .969215 / .969531 |

The package consists of initialization and media fragments. At the same QP
each measured package retains its size and gains about 0.06 dB of PSNR.
CPU medians increase by 1.0% and 5.1% for the two resolutions.

FFmpeg independently decodes both tracks in all three fragments of both
builds at both resolutions. They preserve the video clock, AAC payload and
clock, and increasing DTS. Separate requests in order 2, 0, 1 and 2 reproduce
the corresponding current-build package fingerprints. Each timed output
matches its independently decoded package. The quality comparison uses the
same independently decoded reference frames for both builds at each size.

[Timings](measurements.jsonl) · [Output checks](validation.jsonl) ·
[Seek and repeat checks](seek-validation.jsonl) · [Build and workload settings](metadata.json)

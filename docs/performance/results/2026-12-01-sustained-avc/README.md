# Sustained H.264 transcoding

December 1, 2026 · Intel Core i5-12450H · Ubuntu 24.04 x64 · Mediana Release
Native AOT with .NET 11.0.100 · FFmpeg 6.1.1 with libx264 `veryfast`.

The input is the 30-minute 1280×720 AVC source at approximately 24 fps. Both
programs encode video only, use two-second GOPs, write MPEG-TS to tmpfs and
process all 43,201 pictures. The [input preparation](../2026-11-06-expanded/README.md#inputs-and-preparation)
and [source attribution](../../../real-hd.md) describe the source. Its full
SHA-256 is in the measurement metadata.

## Paired runs

Each row contains one complete pair. Values are **Mediana / FFmpeg**, and
peak RSS is process resident memory. Both engines in each pair use the same
two physical P cores.

| Configuration | Logical CPUs | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes |
| --- | --- | ---: | ---: | ---: | ---: |
| Baseline/CAVLC, serial | 2, 4 | 1,059.499 / 357.022 | 999.791 / 540.943 | 72.38 / 139.27 | 2,319,701,168 / 2,276,207,932 |
| Baseline/CAVLC, buffered | 2, 4 | 793.794 / 291.447 | 1,023.310 / 497.788 | 66.50 / 138.73 | 2,319,701,168 / 2,276,335,396 |
| Fast CABAC, buffered | 0, 6 | 641.490 / 326.574 | 891.382 / 571.638 | 69.38 / 170.95 | 907,384,256 / 674,805,884 |

The two Mediana Baseline/CAVLC outputs are byte-identical. The buffered arm
reduces measured elapsed time by 25.1% against the serial arm. The paired
reference times also varied between the two runs. Both Baseline encoders target
10 Mbit/s and use a two-second rate-control buffer.

The Fast CABAC arm uses Mediana QP26 with temporal quantization and x264
CRF18.45. Mediana takes 1.96× the reference elapsed time and produces 34.5%
more MPEG-TS bytes at the near-equal measured PSNR.

## Independent decode

Values are **Mediana / FFmpeg**. FFmpeg verified all 43,201 pictures of each
output against the source, in presentation order. The two CAVLC Mediana
outputs share the same decoded quality by output hash. The Fast CABAC quality
check decoded complete outputs matching the timed SHA-256 values.

| Configuration | PSNR (dB) | SSIM |
| --- | ---: | ---: |
| Baseline/CAVLC, serial | 45.339201 / 48.890055 | 0.989317 / — |
| Baseline/CAVLC, buffered | 45.339201 / 48.890630 | 0.989317 / 0.996267 |
| Fast CABAC, buffered | 45.404394 / 45.403264 | 0.987800 / 0.990958 |

The buffered CAVLC output DTS are strictly increasing in both files. After
subtracting each stream's first PTS, the maximum source deviation is
1/180,000 s for Mediana and 1/800 s for FFmpeg.

[Process timings](measurements.jsonl) · [Decoded output checks](validation.jsonl) ·
[Input hashes, builds and exact command templates](metadata.json) ·
[Cold HLS transcoding](../2026-12-01-hls/README.md)

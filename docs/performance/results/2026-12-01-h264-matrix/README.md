# H.264 RateDistortion vs x264 veryfast at matched size · December 1, 2026

Mediana `9e51f1fb` · Intel Core i5-12450H, one E core (logical CPU `11`) ·
Ubuntu 24.04.5 LTS x64, Linux 6.8.0-149 · 39 GiB RAM ·
.NET 11.0.0 Release Native AOT. The reference is FFmpeg 6.1.1 with libx264.

Each source contains 150 YUV420 pictures at 30 fps. Both encoders read the
same full Y4M source and write MPEG-TS to tmpfs. Mediana uses Main/CABAC,
RateDistortion, deblocking, pooled buffers, QP26 as the rate controller starting
point and GOP60. The reference uses `veryfast` with one thread, GOP60 and
preset-default B frames. Both use two-second buffers. Reference targets are
4 Mbit/s at 720p and 9 Mbit/s at 1080p. The Mediana target rate is tuned to
match the encoded video payload within 1% before timed runs.

Timings cover fresh process startup, complete encode and transport write.
Each result is the median of three pairs in alternating order. Independent
FFmpeg decoding checks every frame and measures PSNR and SSIM against the
original Y4M. Bytes below count video payload without MPEG-TS overhead.
All twelve source hashes match the November series. Matched outputs differ in
payload by at most 0.90%.

| Input | x264 CPU / elapsed / RSS | Mediana CPU / elapsed / RSS | Elapsed Δ | CPU Δ | Video bytes x264 / Mediana | PSNR x264 / Mediana (dB) | SSIM x264 / Mediana |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| camera-720 | 5.947 s / 6.259 s / 135.9 MB | 6.558 s / 6.778 s / 25.4 MB | +8.3% | +10.3% | 2,563,313 / 2,564,539 | 51.417 / 51.069 | 0.993616 / 0.993058 |
| photo-pan-720 | 2.090 s / 2.092 s / 136.4 MB | 3.355 s / 3.462 s / 25.8 MB | +65.5% | +60.5% | 1,680,101 / 1,676,996 | 56.961 / 52.887 | 0.997875 / 0.994694 |
| noise-720 | 4.217 s / 4.361 s / 133.4 MB | 5.034 s / 5.099 s / 25.8 MB | +16.9% | +19.4% | 2,648,306 / 2,633,683 | 33.683 / 33.721 | 0.699507 / 0.704109 |
| text-720 | 1.308 s / 1.311 s / 134.7 MB | 1.228 s / 1.232 s / 25.3 MB | -6.1% | -6.1% | 785,325 / 788,336 | 71.386 / 59.982 | 0.999997 / 0.999885 |
| animation-720 | 2.079 s / 2.090 s / 135.4 MB | 2.136 s / 2.139 s / 25.3 MB | +2.3% | +2.7% | 2,725,145 / 2,711,421 | 47.029 / 46.494 | 0.997721 / 0.996223 |
| cuts-720 | 4.010 s / 4.233 s / 136.2 MB | 4.702 s / 5.017 s / 25.4 MB | +18.5% | +17.2% | 2,900,762 / 2,926,881 | 50.228 / 48.630 | 0.996264 / 0.995251 |
| camera-1080 | 12.879 s / 14.128 s / 215.7 MB | 13.908 s / 14.618 s / 39.3 MB | +3.5% | +8.0% | 5,763,008 / 5,758,406 | 52.394 / 52.001 | 0.994745 / 0.994227 |
| photo-pan-1080 | 5.573 s / 5.859 s / 218.0 MB | 8.462 s / 9.071 s / 39.7 MB | +54.8% | +51.8% | 4,849,136 / 4,875,052 | 57.177 / 53.679 | 0.997964 / 0.995549 |
| noise-1080 | 9.731 s / 11.969 s / 221.4 MB | 12.442 s / 14.859 s / 40.9 MB | +24.1% | +27.9% | 6,371,633 / 6,365,667 | 33.022 / 33.724 | 0.692651 / 0.702230 |
| text-1080 | 3.236 s / 4.037 s / 221.0 MB | 2.843 s / 3.374 s / 38.8 MB | -16.4% | -12.1% | 1,148,225 / 1,145,072 | 74.423 / 60.765 | 0.999998 / 0.999905 |
| animation-1080 | 4.664 s / 4.681 s / 223.9 MB | 5.063 s / 5.123 s / 39.2 MB | +9.4% | +8.6% | 6,144,548 / 6,164,057 | 48.350 / 47.269 | 0.998220 / 0.996470 |
| cuts-1080 | 8.438 s / 8.444 s / 221.4 MB | 10.052 s / 10.055 s / 39.3 MB | +19.1% | +19.1% | 6,343,153 / 6,321,839 | 50.887 / 49.199 | 0.996819 / 0.995788 |

[Raw timings](measurements.jsonl) · [Rate search](rate-search.jsonl) ·
[Full decoded quality and input hashes](quality.jsonl) · [Conditions](metadata.json) ·
[Input preparation and November comparison](../../../h264-encoding-matrix.md#reproduction)

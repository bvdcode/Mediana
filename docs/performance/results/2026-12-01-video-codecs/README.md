# Complete VP8, VP9, Theora and MPEG-4 Visual decoding · December 1, 2026

Mediana `9e51f1fb` · Intel Core i5-12450H, one E core (logical CPU `11`) ·
Ubuntu 24.04.5 LTS x64, Linux 6.8.0-149 · 39 GiB RAM ·
.NET 11.0.0 Release Native AOT. The reference is FFmpeg 6.1.1.

Both tools decode and SHA-256-hash the native YUV420 planes of every visible
picture. FFmpeg uses one codec thread. Mediana uses one available processor
and its buffer pool. Each case uses three fresh-process pairs with alternating
order. The CPU and elapsed times include startup, decoding and output. RSS
covers the complete process. Times and peak RSS are shown as medians.

Three inputs per codec exercise 240 pictures at 720p, 1,440 pictures at 720p,
and 96 noisy pictures at 360p, all at 24 fps. VP8, VP9 and Theora use newly
generated inputs. Their minute repeats the ten-second clip six times. The
MPEG-4 Visual inputs match the [November report](../2026-11-07-mpeg4/README.md)
by SHA-256 and its minute has 1,440 separately generated pictures.

| Codec and input | Frames | FFmpeg CPU / elapsed / RSS | Mediana CPU / elapsed / RSS | Elapsed Δ | CPU Δ | YUV output check |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| VP8, 720p, 10 s | 240 | 1.932 s / 1.982 s / 71.6 MB | 3.518 s / 3.660 s / 26.9 MB | +84.6% | +82.1% | Every frame hash matches |
| VP8, 720p, 60 s | 1,440 | 11.461 s / 11.624 s / 71.8 MB | 21.376 s / 25.454 s / 33.2 MB | +119.0% | +86.5% | Every frame hash matches |
| VP8, 360p, 4 s, noise | 96 | 0.269 s / 0.286 s / 57.8 MB | 0.570 s / 0.580 s / 19.4 MB | +102.6% | +111.7% | Every frame hash matches |
| VP9, 720p, 10 s | 240 | 2.570 s / 2.577 s / 73.3 MB | 5.817 s / 6.052 s / 30.8 MB | +134.8% | +126.4% | Every frame hash matches |
| VP9, 720p, 60 s | 1,440 | 15.329 s / 15.339 s / 73.3 MB | 35.799 s / 38.747 s / 36.0 MB | +152.6% | +133.5% | Every frame hash matches |
| VP9, 360p, 4 s, noise | 96 | 1.386 s / 1.391 s / 59.7 MB | 3.358 s / 3.416 s / 21.9 MB | +145.5% | +142.2% | Every frame hash matches |
| Theora, 720p, 10 s | 240 | 2.094 s / 2.096 s / 74.9 MB | 2.512 s / 2.532 s / 27.7 MB | +20.8% | +19.9% | Every frame hash matches |
| Theora, 720p, 60 s | 1,440 | 12.355 s / 12.750 s / 74.8 MB | 15.075 s / 15.423 s / 31.6 MB | +21.0% | +22.0% | Every frame hash matches |
| Theora, 360p, 4 s, noise | 96 | 0.861 s / 0.864 s / 59.9 MB | 2.661 s / 2.665 s / 20.3 MB | +208.3% | +208.9% | Every frame hash matches |
| MPEG-4 Visual, 720p, 10 s | 240 | 2.050 s / 2.054 s / 75.9 MB | 1.628 s / 1.631 s / 26.5 MB | -20.6% | -20.6% | PSNR 72.15 dB, max error 3 |
| MPEG-4 Visual, 720p, 60 s | 1,440 | 11.745 s / 12.242 s / 75.5 MB | 9.410 s / 9.545 s / 31.3 MB | -22.0% | -19.9% | PSNR 72.08 dB, max error 3 |
| MPEG-4 Visual, 360p, 4 s, noise | 96 | 0.451 s / 0.453 s / 60.3 MB | 1.057 s / 1.134 s / 20.8 MB | +150.6% | +134.4% | PSNR 63.35 dB, max error 13 |

All three MPEG-4 Visual cases have matching output frame counts and plane
sizes. The sample comparison decodes and checks every YUV byte outside timing.
The other codecs match every decoded picture by SHA-256. Separate frame-clock
comparisons are retained with the output checks.

[Raw timings](measurements.jsonl) · [Frame checks](validation.jsonl) ·
[MPEG-4 Visual sample checks](mpeg4-sample-checks.jsonl) ·
[Input preparation](input-preparation.json) · [Host, builds and arguments](metadata.json)

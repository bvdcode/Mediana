# H.264 Fast/CABAC vs x264 veryfast · December 1, 2026

Mediana `9e51f1fb` · Intel Core i5-12450H, one E core (logical CPU `9`) ·
Ubuntu 24.04.5 LTS x64, Linux 6.8.0-149 · 39 GiB RAM ·
.NET 11.0.0 Release Native AOT. Reference FFmpeg 6.1.1 with libx264.

Both tools read the full Y4M input and write MPEG-TS to tmpfs. Mediana runs
Main/CABAC Fast at QP26, GOP48, with deblocking disabled. FFmpeg uses one
encoder thread and x264 `veryfast`. The *Main* rows configure Main/CABAC, no
B frames, one reference frame, GOP48 and disabled scene cuts. The *default*
rows use the preset's ordinary profile, B frames and GOP policy.

The three sources are 24 fps YUV420. Natural is 720p with 288 frames. Motion
is 360p with 192 frames. Flat is 720p with 192 frames. FFmpeg calculates
source PSNR on every decoded frame. Each x264 pair brackets Mediana's PSNR
with actual measured settings. Negative Δ values mean lower Mediana time.

| Clip | x264 | QP x264 | PSNR x264 / Mediana (dB) | CPU x264 / Mediana (s) | Elapsed x264 / Mediana (s) | Elapsed Δ | CPU Δ | Peak RSS x264 / Mediana (MiB) | Video bytes x264 / Mediana |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Natural | Main | 25 | 44.638 / 43.536 | 2.484 / 3.504 | 2.486 / 3.511 | +41.2% | +41.0% | 80.3 / 62.6 | 1,736,312 / 2,139,957 |
| Natural | Main | 27 | 43.277 / 43.536 | 2.244 / 3.494 | 2.245 / 3.501 | +56.0% | +55.7% | 79.4 / 62.6 | 1,318,137 / 2,139,957 |
| Natural | default | 25 | 44.511 / 43.536 | 3.478 / 3.472 | 3.479 / 3.477 | -0.1% | -0.2% | 105.5 / 62.7 | 1,302,143 / 2,139,957 |
| Natural | default | 27 | 43.347 / 43.536 | 3.264 / 3.490 | 3.265 / 3.495 | +7.1% | +6.9% | 106.1 / 62.6 | 1,011,813 / 2,139,957 |
| Motion | Main | 25 | 47.549 / 46.315 | 0.556 / 0.591 | 0.557 / 0.595 | +6.9% | +6.3% | 58.3 / 25.4 | 1,074,302 / 1,242,740 |
| Motion | Main | 26 | 46.304 / 46.315 | 0.543 / 0.598 | 0.544 / 0.601 | +10.6% | +10.1% | 58.0 / 25.3 | 984,556 / 1,242,740 |
| Motion | default | 23 | 47.697 / 46.315 | 0.829 / 0.611 | 0.830 / 0.615 | -25.9% | -26.3% | 65.5 / 25.6 | 1,018,541 / 1,242,740 |
| Motion | default | 25 | 45.962 / 46.315 | 0.794 / 0.616 | 0.795 / 0.625 | -21.4% | -22.4% | 65.3 / 25.5 | 878,739 / 1,242,740 |
| Flat | Main | 28 | 53.560 / 56.129 | 0.927 / 0.418 | 0.929 / 0.422 | -54.6% | -54.9% | 77.6 / 70.8 | 24,386 / 30,480 |
| Flat | Main | 29 | 56.443 / 56.129 | 0.918 / 0.389 | 0.919 / 0.393 | -57.2% | -57.7% | 75.5 / 64.8 | 24,894 / 30,480 |
| Flat | default | 28 | 53.560 / 56.129 | 1.214 / 0.388 | 1.215 / 0.392 | -67.7% | -68.0% | 102.3 / 73.4 | 12,708 / 30,480 |
| Flat | default | 29 | 56.377 / 56.129 | 1.214 / 0.387 | 1.216 / 0.390 | -67.9% | -68.1% | 100.0 / 64.9 | 12,828 / 30,480 |

Time and peak memory are medians of six fresh processes per side and endpoint.
Process CPU includes user and system time. Elapsed time includes the complete
encoding and transport write. Annex-B video sizes are summed from demuxed video
packets. Complete transport hashes match across repeated runs of each setting.

[Individual timings](measurements.jsonl) · [Full-stream PSNR and size](quality.jsonl) ·
[Input SHA-256 and measurement conditions](metadata.json) ·
[November results](../../../h264-cabac-encoding.md#november-comparison)

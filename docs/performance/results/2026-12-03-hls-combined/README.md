# Cold HLS with local CAVLC and motion-priced B pictures

Each fresh process requests the first six seconds, decodes and converts
video and audio, then writes fMP4 HLS to memory-backed storage. Mediana
includes the local CAVLC reconstruction, packed CABAC and motion-priced B
pictures. The reference uses FFmpeg 6.1.1 and libx264 High `veryfast`.
Both run on E cores 10 and 11 and encode stereo AAC at 192 kbit/s.

Timing medians are from three rotated processes for each engine. Values
are Mediana / FFmpeg. CPU time includes user and system time. Other CPU is
estimated from scheduler counters on the assigned cores.

| Six-second output | Elapsed (s) | CPU (s) | Peak RSS (MiB) | Other CPU (s) |
| --- | ---: | ---: | ---: | ---: |
| Synthetic 1280×720 | 2.00 / 1.97 | 3.47 / 3.49 | 78.25 / 184.12 | 0.10 / -0.01 |
| Synthetic 1920×1080 | 2.29 / 2.67 | 4.24 / 5.00 | 148.00 / 294.74 | 0.02 / 0.01 |
| Film 1280×720 | 1.51 / 1.52 | 2.85 / 2.60 | 115.00 / 168.42 | 0.02 / 0.11 |
| Portrait 1080×1920 | 6.40 / 7.28 | 12.20 / 13.87 | 205.50 / 303.96 | 0.13 / 0.06 |
| Portrait 720×1280 | 4.56 / 4.22 | 8.88 / 7.98 | 157.00 / 195.64 | 0.11 / 0.16 |

Each reference CRF was chosen from independently decoded measurements
within 0.15 dB of the Mediana output's PSNR. Size includes the fMP4
initialization section and first media fragment. Both quality metrics
use the same source pictures, resized with the area filter when needed.

| Output | QP / CRF | Package bytes | Mediana size change | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| Synthetic 1280×720 | 34 / 26.18 | 1,396,569 / 712,710 | +96.0% | 41.557 / 41.542 | 0.991277 / 0.991563 |
| Synthetic 1920×1080 | 32 / 25.08 | 3,785,661 / 2,638,272 | +43.5% | 42.281 / 42.221 | 0.992330 / 0.992767 |
| Film 1280×720 | 25 / 18.27 | 2,576,922 / 1,950,299 | +32.1% | 46.002 / 45.993 | 0.989773 / 0.990762 |
| Portrait 1080×1920 | 25 / 22.76 | 3,256,736 / 2,972,319 | +9.6% | 46.748 / 46.681 | 0.984514 / 0.984750 |
| Portrait 720×1280 | 27 / 23.21 | 1,141,770 / 948,444 | +20.4% | 46.456 / 46.434 | 0.985457 / 0.985655 |

The timed fingerprints match the independently decoded packages. Video
presentation timestamps match the source cadence. DTS increase on both
tracks, and the first audio and video presentation timestamps differ by
no more than one AAC frame. The native portrait rendition takes 6.40 s
in Mediana. The other four outputs take less than six seconds.

[Configuration](metadata.json) · [Timings](measurements.jsonl) ·
[Independent playback](validation.jsonl) · [Quality calibration](calibration.jsonl) ·
[Default and v3 Native AOT targets](../2026-12-03-h264-aot-targets/README.md)

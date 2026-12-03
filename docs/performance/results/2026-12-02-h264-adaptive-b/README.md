# Adaptive H.264 B-picture transforms

December 2, 2026 · Intel Core i5-12450H · Ubuntu 24.04 x64 · Mediana .NET 11
Native AOT (x86-64-v3) · FFmpeg 6.1.1 with libx264 `veryfast`.

## Cold HLS segment generation

Three rotated fresh-process rounds on E cores 10 and 11 use the same
AVC/AAC phone recording. Each command writes the first six seconds as
fMP4 HLS. Both Mediana arms use the same binary, one B picture per
eligible group and three indexed two-second closed GOPs. The adaptive arm
adds `--adaptive-b-transform` to `--b-pictures`. Both engines encode
stereo AAC at a target of 192 kbit/s. Mediana uses QP25 and QP27 at native
and scaled sizes, respectively. FFmpeg uses CRF23.08 and CRF23.21.

Size is the combined initialization and media fragment. The table gives
timing medians and the estimated median other CPU activity on the pinned
cores from system counters.

| Output | Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | fMP4 bytes | PSNR (dB) | SSIM | Other CPU (s) |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1080×1920 | Mediana 4×4 | 7.458 | 13.45 | 172.62 | 3,306,704 | 46.279 | 0.983199 | 1.47 |
| 1080×1920 | Mediana adaptive | 7.164 | 13.38 | 173.50 | 3,135,498 | 46.539 | 0.983715 | 0.89 |
| 1080×1920 | FFmpeg/libx264 | 11.161 | 14.79 | 300.12 | 2,778,138 | 46.555 | 0.984460 | 4.80 |
| 720×1280 | Mediana 4×4 | 5.473 | 9.75 | 136.50 | 1,145,199 | 45.867 | 0.983689 | 1.10 |
| 720×1280 | Mediana adaptive | 5.538 | 9.89 | 133.12 | 1,091,473 | 46.179 | 0.984308 | 1.03 |
| 720×1280 | FFmpeg/libx264 | 5.181 | 8.57 | 194.95 | 948,444 | 46.434 | 0.985655 | 1.17 |

At 1080×1920, adaptive transforms reduce combined fMP4 size by 5.18% and increase PSNR by 0.260 dB at the same QP. Median CPU changes by -0.52%.

At 720×1280, adaptive transforms reduce combined fMP4 size by 4.69% and increase PSNR by 0.312 dB at the same QP. Median CPU changes by +1.44%.

All timed runs repeat the fingerprint for their corresponding encoder
and resolution. FFmpeg independently checks 180 video pictures, 283 AAC
packets and the decoded quality in each output. The normalized video PTS
match the input cadence, and DTS increase on both tracks. The first audio
and video presentation timestamps differ by at most 21.333 ms.

A separate 18-second source verifies three fragments each at 1280×720
and 960×540. Repeated and out-of-order requests reproduce each fragment.
Decode checks 144 pictures and 69 B pictures per fragment with the same
video clocks and identical encoded audio across the Mediana modes.

Whole-video conversion through the same public encoder options also
repeats the checked fingerprints at QP25 on film, a concatenated video
with a cut, a phone recording and a synthetic source.

[Timings](measurements.jsonl) · [Decoded outputs](validation.jsonl) ·
[Seek and repeat checks](seek-validation.jsonl) ·
[Whole-video checks](transcode-excerpts.jsonl) · [Settings](metadata.json)

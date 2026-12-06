# Intra-frame video decoding performance

[Performance index](README.md) · [Measurement contract](methodology.md)

[Other video decoding](video.md) · [Video encoding and transcoding](video-encoding.md)

<!-- comparisons:start -->

| Case | Operation / representative workload | Implementation | Track | Compared with | CPU model | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |
| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| <a id="prores-decode-422"></a>`prores-decode-422` | decode: Complete FATE ProRes 422 Standard 1080i MOV to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 ProRes | Intel Core i5-12450H | 96 ms / 92 ms / 84 MB | 43 ms / 42 ms / 26 MB | -53.7% | -55.5% | [Measurements](results/2026-12-06-prores-corpus/README.md) · 2 frames with matching clocks. Native YUV PSNR 94.18 dB, max error 1 |
| <a id="prores-decode-422-proxy-fate"></a>`prores-decode-422-proxy-fate` | decode: Complete FATE ProRes 422 Proxy 1080i MOV to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 ProRes | Intel Core i5-12450H | 97 ms / 91 ms / 85 MB | 41 ms / 41 ms / 26 MB | -54.6% | -57.0% | [Measurements](results/2026-12-06-prores-corpus/README.md) · 2 frames with matching clocks. Native YUV PSNR 84.42 dB, max error 4 |
| <a id="prores-decode-422-lt-fate"></a>`prores-decode-422-lt-fate` | decode: Complete FATE ProRes 422 LT 1080i MOV to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 ProRes | Intel Core i5-12450H | 97 ms / 92 ms / 84 MB | 43 ms / 42 ms / 26 MB | -54.0% | -55.9% | [Measurements](results/2026-12-06-prores-corpus/README.md) · 2 frames with matching clocks. Native YUV PSNR 89.74 dB, max error 1 |
| <a id="prores-decode-422-hq-fate"></a>`prores-decode-422-hq-fate` | decode: Complete FATE ProRes 422 HQ 1080i MOV to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 ProRes | Intel Core i5-12450H | 95 ms / 93 ms / 84 MB | 43 ms / 42 ms / 27 MB | -54.4% | -55.1% | [Measurements](results/2026-12-06-prores-corpus/README.md) · 2 frames with matching clocks. Native YUV PSNR 105.96 dB, max error 1 |
| <a id="prores-decode-422-gray-fate"></a>`prores-decode-422-gray-fate` | decode: Complete FATE ProRes 422 576i MOV with omitted chroma to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 ProRes | Intel Core i5-12450H | 48 ms / 47 ms / 60 MB | 22 ms / 22 ms / 20 MB | -54.0% | -54.3% | [Measurements](results/2026-12-06-prores-corpus/README.md) · 2 frames with matching clocks. Native YUV PSNR 63.12 dB, max error 1 |
| <a id="prores-decode-422-aerial"></a>`prores-decode-422-aerial` | decode: Complete six-second Xiph Aerial ProRes 422 Standard 720p30 MOV | Partial | heavy | FFmpeg 6.1.1 ProRes | Intel Core i5-12450H | 3,068 ms / 2,132 ms / 107 MB | 6,068 ms / 6,063 ms / 32 MB | +184.4% | +97.8% | [Measurements](results/2026-12-06-prores-corpus/README.md) · 180 frames with matching clocks. Native YUV PSNR 75.59 dB, max error 1 |
| <a id="dv-decode-dv25"></a>`dv-decode-dv25` | decode: Complete six-second Xiph Aerial PAL DV25 Type-2 AVI | Partial | ordinary | FFmpeg 6.1.1 DV | Intel Core i5-12450H | 509 ms / 291 ms / 62 MB | 734 ms / 733 ms / 21 MB | +152.0% | +44.2% | [Measurements](results/2026-12-06-video-formats/README.md) · 150 frames with matching clocks. Native YUV PSNR 63.00 dB, max error 1 |
| <a id="ffv1-decode-v3"></a>`ffv1-decode-v3` | decode: Complete six-second Xiph Aerial FFV1 v3 AVI with four slices and CRCs | Partial | heavy | FFmpeg 6.1.1 FFV1 | Intel Core i5-12450H | 9,649 ms / 9,362 ms / 69 MB | 13,675 ms / 13,668 ms / 28 MB | +46.0% | +41.7% | [Measurements](results/2026-12-06-video-formats/README.md) · All 180 frame hashes and timings match |
| <a id="mjpeg-decode-avi"></a>`mjpeg-decode-avi` | decode: Complete six-second Xiph Aerial Motion JPEG AVI to RGBA frame hashes | Partial | heavy | FFmpeg 6.1.1 MJPEG | Intel Core i5-12450H | 2,730 ms / 1,895 ms / 99 MB | 8,981 ms / 8,969 ms / 37 MB | +373.3% | +228.9% | [Measurements](results/2026-12-06-video-formats/README.md) · 180 frames with matching clocks. RGBA PSNR 47.87 dB, max error 41 |

<!-- comparisons:end -->

# HEVC and other video decoding performance

[Performance index](README.md) · [Measurement contract](methodology.md)

[H.264 decoding](video-avc.md) · [H.264 Annex B](video-avc-annexb.md) ·
[AV1 decoding](video-av1.md) · [MPEG video decoding](video-mpeg.md) ·
[VP8 and VP9 decoding](video-vpx.md) · [Intra-frame video decoding](video-intra.md) ·
[Video encoding and transcoding](video-encoding.md)

<!-- comparisons:start -->

| Case | Operation / representative workload | Implementation | Track | Compared with | CPU model | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |
| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| <a id="hevc-decode-main"></a>`hevc-decode-main` | decode: Complete 300-frame Foreman CIF HEVC Main 8-bit MP4 to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 HEVC | Intel Core i5-12450H | 323 ms / 254 ms / 70 MB | 1,054 ms / 1,036 ms / 23 MB | +307.3% | +226.7% | [Measurements](results/2026-12-06-hevc-corpus/README.md) · All 300 native frame hashes and timings match |
| <a id="hevc-decode-main10"></a>`hevc-decode-main10` | decode: Complete 300-frame Foreman CIF HEVC Main 10-bit MP4 to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 HEVC | Intel Core i5-12450H | 454 ms / 320 ms / 73 MB | 1,017 ms / 1,005 ms / 26 MB | +214.3% | +123.8% | [Measurements](results/2026-12-06-hevc-corpus/README.md) · All 300 native frame hashes and timings match |
| <a id="hevc-decode-itu-main10-initqp"></a>`hevc-decode-itu-main10-initqp` | decode: Complete 90-frame ITU INITQP Main 10 I/P/B sequence to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 HEVC | Intel Core i5-12450H | 212 ms / 170 ms / 75 MB | 429 ms / 425 ms / 21 MB | +150.3% | +102.8% | [Measurements](results/2026-12-06-hevc-itu/README.md) · All 90 native frame hashes and timings match; official YUV digest verified |
| <a id="hevc-decode-itu-main10-pcm"></a>`hevc-decode-itu-main10-pcm` | decode: Complete 8-frame ITU Main 10 PCM conformance sequence to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 HEVC | Intel Core i5-12450H | 59 ms / 59 ms / 74 MB | 37 ms / 36 ms / 19 MB | -39.2% | -38.1% | [Measurements](results/2026-12-10-hevc-itu-pcm/README.md) · All eight native frame hashes and timings match; official YUV digest verified |
| <a id="theora-decode-video"></a>`theora-decode-video` | decode: Complete 10-frame FATE Theora Ogg with a cropped picture | Partial | ordinary | FFmpeg 6.1.1 Theora | Intel Core i5-12450H | 53 ms / 54 ms / 69 MB | 38 ms / 37 ms / 26 MB | -31.5% | -29.7% | [Measurements](results/2026-12-06-video-formats/README.md) · All 10 frame hashes and timings match |

<!-- comparisons:end -->

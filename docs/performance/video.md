# H.264, HEVC and other video decoding performance

[Performance index](README.md) · [Measurement contract](methodology.md)

[AV1 decoding](video-av1.md) · [MPEG video decoding](video-mpeg.md) ·
[Intra-frame video decoding](video-intra.md) · [Video encoding and transcoding](video-encoding.md)

<!-- comparisons:start -->

| Case | Operation / representative workload | Implementation | Track | Compared with | CPU model | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |
| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| <a id="avc-decode-december"></a>`avc-decode-december` | decode: December 1: decode and hash all 360 frames at 720p12 | Partial | ordinary | FFmpeg 6.1.1 | Intel Core i5-12450H | 2,409 ms / 2,410 ms / 80 MB | 1,986 ms / 1,986 ms / 35 MB | -17.6% | -17.6% | [Measurements](results/2026-12-01-h264/README.md) · All 360 YUV frame hashes match |
| <a id="avc-decode-30m"></a>`avc-decode-30m` | decode: All 43201 frames of a 30-minute 720p video; native YUV decoding plus per-frame SHA-256 | Partial | heavy | FFmpeg | Intel Core i5-12450H | 293,332 ms / 229,978 ms / 103 MB | 357,905 ms / 361,209 ms / 96 MB | +57.1% | +22.0% | [Measurements](results/2026-12-01-refresh/README.md) · All 43,201 YUV frame hashes match. Frame timestamps differ |
| <a id="avc-local-cavlc-decode-chapter"></a>`avc-local-cavlc-decode-chapter` | decode: Complete 180-second 720p24 CAVLC H.264 decode on P cores 2 and 4 | Partial | heavy | Mediana before local CAVLC reconstruction | Intel Core i5-12450H | 23,890 ms / 23,750 ms / 42 MB | 20,900 ms / 20,670 ms / 42 MB | -13.0% | -12.5% | [Measurements](results/2026-12-03-h264-cavlc-reconstruction/README.md) · All 4,321 decoded YUV pictures match FFmpeg |
| <a id="hevc-decode-main"></a>`hevc-decode-main` | decode: Complete 300-frame Foreman CIF HEVC Main 8-bit MP4 to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 HEVC | Intel Core i5-12450H | 323 ms / 254 ms / 70 MB | 1,054 ms / 1,036 ms / 23 MB | +307.3% | +226.7% | [Measurements](results/2026-12-06-hevc-corpus/README.md) · All 300 native frame hashes and timings match |
| <a id="hevc-decode-main10"></a>`hevc-decode-main10` | decode: Complete 300-frame Foreman CIF HEVC Main 10-bit MP4 to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 HEVC | Intel Core i5-12450H | 454 ms / 320 ms / 73 MB | 1,017 ms / 1,005 ms / 26 MB | +214.3% | +123.8% | [Measurements](results/2026-12-06-hevc-corpus/README.md) · All 300 native frame hashes and timings match |
| <a id="hevc-decode-itu-main10-initqp"></a>`hevc-decode-itu-main10-initqp` | decode: Complete 90-frame ITU INITQP Main 10 I/P/B sequence to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 HEVC | Intel Core i5-12450H | 212 ms / 170 ms / 75 MB | 429 ms / 425 ms / 21 MB | +150.3% | +102.8% | [Measurements](results/2026-12-06-hevc-itu/README.md) · All 90 native frame hashes and timings match; official YUV digest verified |
| <a id="vp8-decode-dash-webm"></a>`vp8-decode-dash-webm` | decode: Complete 812-frame 320×240 VP8 WebM to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 VP8 | Intel Core i5-12450H | 436 ms / 306 ms / 57 MB | 1,369 ms / 1,345 ms / 26 MB | +340.4% | +213.9% | [Measurements](results/2026-12-06-video-corpus/README.md) · All 812 native frame hashes and timings match |
| <a id="vp9-decode-profile0"></a>`vp9-decode-profile0` | decode: Complete 50-frame FATE Akiyo VP9 Profile 0 WebM to native frame hashes | Partial | ordinary | FFmpeg 6.1.1 VP9 | Intel Core i5-12450H | 66 ms / 59 ms / 58 MB | 88 ms / 86 ms / 20 MB | +46.1% | +33.4% | [Measurements](results/2026-12-06-video-formats/README.md) · All 50 frame hashes and PTS match. 17 durations differ and the final duration is unknown in Mediana |
| <a id="theora-decode-video"></a>`theora-decode-video` | decode: Complete 10-frame FATE Theora Ogg with a cropped picture | Partial | ordinary | FFmpeg 6.1.1 Theora | Intel Core i5-12450H | 53 ms / 54 ms / 69 MB | 38 ms / 37 ms / 26 MB | -31.5% | -29.7% | [Measurements](results/2026-12-06-video-formats/README.md) · All 10 frame hashes and timings match |

<!-- comparisons:end -->

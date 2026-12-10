# H.264 decoding performance

[Performance index](README.md) · [Measurement contract](methodology.md) ·
[H.264 Annex B](video-avc-annexb.md) · [Video encoding and transcoding](video-encoding.md)

<!-- comparisons:start -->

| Case | Operation / representative workload | Implementation | Track | Compared with | CPU model | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |
| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| <a id="avc-decode-december"></a>`avc-decode-december` | decode: December 1: decode and hash all 360 frames at 720p12 | Partial | ordinary | FFmpeg 6.1.1 | Intel Core i5-12450H | 2,409 ms / 2,410 ms / 80 MB | 1,986 ms / 1,986 ms / 35 MB | -17.6% | -17.6% | [Measurements](results/2026-12-01-h264/README.md) · All 360 YUV frame hashes match |
| <a id="avc-decode-30m"></a>`avc-decode-30m` | decode: All 43201 frames of a 30-minute 720p video; native YUV decoding plus per-frame SHA-256 | Partial | heavy | FFmpeg | Intel Core i5-12450H | 293,332 ms / 229,978 ms / 103 MB | 357,905 ms / 361,209 ms / 96 MB | +57.1% | +22.0% | [Measurements](results/2026-12-01-refresh/README.md) · All 43,201 YUV frame hashes match. Frame timestamps differ |
| <a id="avc-local-cavlc-decode-chapter"></a>`avc-local-cavlc-decode-chapter` | decode: Complete 180-second 720p24 CAVLC H.264 decode on P cores 2 and 4 | Partial | heavy | Mediana before local CAVLC reconstruction | Intel Core i5-12450H | 23,890 ms / 23,750 ms / 42 MB | 20,900 ms / 20,670 ms / 42 MB | -13.0% | -12.5% | [Measurements](results/2026-12-03-h264-cavlc-reconstruction/README.md) · All 4,321 decoded YUV pictures match FFmpeg |
| <a id="avc-decode-mono-mp4-10"></a>`avc-decode-mono-mp4-10` | decode: Complete 12-picture Ten-bit monochrome MP4 with weighted CABAC I/P/B pictures decode | Partial | ordinary | FFmpeg 6.1.1 H.264 | Intel Core i5-12450H | 38 ms / 39 ms / 58 MB | 8 ms / 9 ms / 20 MB | -77.7% | -78.1% | [Measurements](results/2026-12-10-avc-monochrome/README.md) · 12 pictures. Luma, PTS and duration match FFmpeg. |
| <a id="avc-decode-gap-avi-mr4"></a>`avc-decode-gap-avi-mr4` | decode: MR4 Baseline in AVI with indexed presentation clocks, 300 pictures to native hashes | Partial | ordinary | FFmpeg 6.1.1 H.264 | Intel Core i5-12450H | 115 ms / 116 ms / 60 MB | 97 ms / 98 ms / 23 MB | -15.7% | -15.4% | [Measurements](results/2026-12-10-avc-frame-number-gaps/README.md) · 300 frames, relative PTS and durations match FFmpeg. FFmpeg starts 0.4 seconds later. |
| <a id="avc-decode-gap-mp4-padded-pps"></a>`avc-decode-gap-mp4-padded-pps` | decode: Complete 300-picture MR4 MP4 with frame number gaps and padded AVC PPS | Partial | ordinary | FFmpeg 6.1.1 H.264 | Intel Core i5-12450H | 99 ms / 100 ms / 59 MB | 88 ms / 88 ms / 23 MB | -11.7% | -11.4% | [Measurements](results/2026-12-10-avc-frame-number-gaps/README.md) · All 300 native pictures, absolute PTS and durations match. Compatible decoding reports PPS zero padding. |
| <a id="avc-decode-alpha-itu-mp4"></a>`avc-decode-alpha-itu-mp4` | decode: ITU alphaconformanceG in MP4, 40 pictures with indexed movie timestamps | Partial | ordinary | FFmpeg 6.1.1 H.264 with alpha assembly | Intel Core i5-12450H | 207 ms / 208 ms / 74 MB | 314 ms / 314 ms / 42 MB | +51.1% | +51.5% | [Measurements](results/2026-12-10-avc-alpha/README.md) · All 40 YUVA frames match FFmpeg and archived planes. MP4 clocks match. |

<!-- comparisons:end -->

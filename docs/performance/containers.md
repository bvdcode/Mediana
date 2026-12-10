# Container and packet framing performance

[Performance index](README.md) · [Measurement contract](methodology.md)

[Ordinary streaming workloads](streaming.md) · [Heavy streaming workloads](streaming-heavy.md)

<!-- comparisons:start -->

| Case | Operation / representative workload | Implementation | Track | Compared with | CPU model | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |
| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| <a id="flac-decode-id3v2"></a>`flac-decode-id3v2` | decode: Complete native FLAC with leading ID3v2 and trailing ID3v1 to native PCM | Partial | ordinary | FFmpeg 6.1.1 FLAC | Intel Core i5-12450H | 54 ms / 51 ms / 55 MB | 42 ms / 33 ms / 14 MB | -34.5% | -22.5% | [Measurements](results/2026-12-10-flac-id3-framing/README.md) · 721,476 samples/channel in identical S32LE |
| <a id="flac-decode-ogg-legacy"></a>`flac-decode-ogg-legacy` | decode: Complete 126.6-second stereo legacy FLAC-in-Ogg track to native PCM | Partial | ordinary | FFmpeg 6.1.1 FLAC | Intel Core i5-12450H | 164 ms / 148 ms / 56 MB | 323 ms / 247 ms / 21 MB | +67.1% | +96.6% | [Measurements](results/2026-12-10-ogg-flac-legacy/README.md) · 5,583,744 samples/channel in identical S32LE |
| <a id="flac-decode-ogg-legacy-shared-page"></a>`flac-decode-ogg-legacy-shared-page` | decode: Complete 205.5-second stereo legacy Ogg FLAC with metadata and audio on the same page | Partial | ordinary | FFmpeg 6.1.1 FLAC | Intel Core i5-12450H | 265 ms / 233 ms / 56 MB | 555 ms / 452 ms / 22 MB | +93.7% | +109.3% | [Measurements](results/2026-12-10-ogg-flac-legacy/README.md) · 9,062,784 samples/channel in identical S32LE |
| <a id="remux-hls"></a>`remux-hls` | write: Complete 30-minute AVC/AAC MP4 to MPEG-TS stream copy | Partial | heavy | FFmpeg | Intel Core i5-12450H | 1,935 ms / 1,770 ms / 67 MB | 2,047 ms / 1,518 ms / 34 MB | -14.2% | +5.8% | [Measurements](results/2026-12-01-refresh/README.md) · All 43,201 decoded frames and copied AAC access units match the source |
| <a id="ogg-index"></a>`ogg-index` | read: Complete 1800-second Ogg Opus scan and all encoded payload bytes | Partial | heavy | FFmpeg | Intel Core i5-12450H | 575 ms / 400 ms / 55 MB | 270 ms / 155 ms / 22 MB | -61.2% | -53.1% | [Measurements](results/2026-12-01-refresh/README.md) · All 14,387,962 encoded payload bytes match |
| <a id="ivf-read-video"></a>`ivf-read-video` | read: Read every AV1 or VP9 IVF packet with timestamps | Partial | ordinary | FFmpeg IVF | — | — | — | — | — | [Related measurements](results/2026-12-06-video-corpus/README.md); target run open |
| <a id="av1-obu-read"></a>`av1-obu-read` | read: Read 120 complete UVG Bosphorus low-overhead OBU temporal units | Partial | ordinary | FFmpeg 6.1.1 OBU demuxer and muxer | Intel Core i5-12450H | 45 ms / 44 ms / 55 MB | 8 ms / 7 ms / 15 MB | -84.8% | -81.1% | [Measurements](results/2026-12-06-av1-obu/README.md) · All 1,423,333 input bytes match |
| <a id="av1-annexb-read"></a>`av1-annexb-read` | read: Read 120 complete UVG Bosphorus Annex B temporal units to sized OBUs | Partial | ordinary | FFmpeg 6.1.1 AV1 demuxer and OBU muxer | Intel Core i5-12450H | 44 ms / 44 ms / 55 MB | 8 ms / 7 ms / 13 MB | -85.1% | -82.4% | [Measurements](results/2026-12-06-av1-annexb/README.md) · All 1,423,333 sized OBU bytes match |

<!-- comparisons:end -->

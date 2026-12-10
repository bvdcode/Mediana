# FATE VP8 alpha and ordinary VP8 decoding

[VP8 decoder](../../../vp8.md) · [Video reports](../../reports-video.md) ·
[Original FATE inputs](https://fate-suite.ffmpeg.org/)

The original `vp8_alpha/vp8_video_with_alpha.webm` has 120 visible pictures.
All 120 native YUVA420 hashes and presentation timestamps match FFmpeg 6.1.1
with libvpx. The 120 BlockAdditional payloads total 115,675 bytes. The packet
reader preserves each original payload and exposes the same backing bytes
through the coded-alpha side-data kind. The original file places a SimpleBlock
key-frame flag inside its first BlockGroup. Matroska compatible mode reports
one warning and uses the block's reference fields for dependency semantics.
[WebM alpha channel](https://wiki.webmproject.org/alpha-channel) ·
[RFC 9559 Block structure](https://www.rfc-editor.org/rfc/rfc9559.html#section-10.1) ·
[Side-data verification](block-additional.json)

Mediana uses the observed 32, 33 or 34 ms clock intervals between successive
presentations. The final interval is unspecified. FFmpeg emits a fixed 33 ms
on each decoded picture. Alpha bytes match libvpx on PNG previews at the
first PTS and after an indexed seek to 1.7 s.
[Timing checks](timing.json) · [PNG alpha checks](preview-alpha.json)

## FFmpeg comparison

Three alternating fresh-process pairs use logical CPUs 2 and 4 on an Intel
Core i5-12450H. Mediana `f8113706` uses Linux x64 .NET 11 Native AOT.
FFmpeg permits two decoder threads and one rawvideo encoder thread. All runs
decode to EOF and hash each native plane. The table lists process medians.

| Input | Pictures / native bytes | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / FFmpeg CPU |
| --- | ---: | ---: | ---: | ---: |
| 320×213 WebM with color and alpha | 120 / 20,467,200 | 0.116 s / 0.109 s / 57.7 MB | 0.242 s / 0.235 s / 22.4 MB | 2.08× |
| 640×360 DASH color | 812 / 280,627,200 | 1.083 s / 0.787 s / 59.4 MB | 3.525 s / 3.464 s / 28.4 MB | 3.25× |
| 320×240 DASH color | 812 / 93,542,400 | 0.454 s / 0.493 s / 57.0 MB | 1.385 s / 1.342 s / 27.3 MB | 3.05× |

## Ordinary VP8 before and after

The earlier and current builds match byte for byte on both DASH outputs,
including all 1,624 picture clocks and durations. The earlier build rejects
the original alpha WebM during opening.

| Input | `8f5bb0ad` CPU / elapsed / peak RSS | `f8113706` CPU / elapsed / peak RSS | CPU change | CPU ranges before / after |
| --- | ---: | ---: | ---: | ---: |
| 640×360 DASH color | 3.334 s / 3.277 s / 28.7 MB | 3.348 s / 3.290 s / 27.9 MB | +0.4% | 3.300–3.371 s / 3.266–3.396 s |
| 320×240 DASH color | 1.411 s / 1.360 s / 27.3 MB | 1.352 s / 1.299 s / 27.0 MB | -4.2% | 1.362–1.506 s / 1.331–1.526 s |

All 17 original `vp8-test-vectors-r1` IVF inputs produce the same complete
framehash output before and after. All 844 pictures and PTS match FFmpeg.
Mediana leaves IVF durations unspecified.
[Per-input IVF checks](fate-ivf-validation.jsonl)

[Process measurements](measurements.jsonl) · [Frame validation](validation.jsonl) ·
[Commands and fingerprints](metadata.json) · [Build identities](builds.json)

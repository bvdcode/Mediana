# MPEG-2 elementary stream decode

`Mpeg2ElementaryReaderFactory` recognizes the opening sequence header and
extension from [H.262](https://www.itu.int/rec/T-REC-H.262/en). It publishes
stream geometry, profile and nominal frame rate. Reading returns untimed
byte fragments in source order. The decoder outputs a relative
presentation timeline starting at zero using each sequence's frame period.
Access is sequential and the declared duration is unknown.

[FATE `tcela-6.bits`](https://fate-suite.ffmpeg.org/mpeg2/tcela-6.bits) contains
four interlaced 720 × 480 pictures in Main profile. Each coded picture
contains both fields. Aerial uses the same 360 progressive pictures from the
[MPEG-2 corpus comparison](../2026-12-06-mpeg2-corpus/README.md). Extract the
elementary stream without re-encoding using the following command.

```sh
ffmpeg -i xiph-aerial-mpeg2-720p.ts -map 0:v:0 -c:v copy \
  -f mpeg2video xiph-aerial-mpeg2-720p.m2v
```

FFmpeg 6.1.1 was given the nominal 30 fps clock for both inputs and its
presentation timeline was shifted to zero with `setpts=PTS-STARTPTS`.
Both implementations decode to EOF and write native YUV frame hashes.

## Complete decode

Mediana `b7c878a5` is a .NET 11 Native AOT build for Linux x64. Five fresh
process pairs share logical CPUs 2 and 4 on an Intel Core i5-12450H. FFmpeg
uses two decode threads and one output thread. Input and output are RAM-backed.
Each table cell reports median CPU time, elapsed time and decimal peak RSS.

| Input | FFmpeg CPU / elapsed / RSS | Mediana CPU / elapsed / RSS |
| --- | ---: | ---: |
| FATE Tcela | 52.4 ms / 51.3 ms / 58.6 MB | 28.4 ms / 27.8 ms / 20.3 MB |
| Xiph Aerial 720p30 | 1,763 ms / 1,407 ms / 74.8 MB | 1,757 ms / 1,742 ms / 29.5 MB |

Every presentation timestamp, duration and frame size agrees. Separate
raw native-plane runs compare sample differences across all frames.

| Input | Frames | Decoded bytes per engine | Max error Y / Cb / Cr | PSNR (dB) |
| --- | ---: | ---: | ---: | ---: |
| FATE Tcela | 4 | 2,073,600 | 2 / 2 / 2 | 66.10 |
| Xiph Aerial | 360 | 497,664,000 | 3 / 2 / 2 | 66.09 |

Use `video-corpus-yuv input output.yuv 0` to obtain Mediana's native planes.
FFmpeg uses `-map 0:0 -pix_fmt yuv420p -fps_mode passthrough -f rawvideo`.
The native Aerial samples match the corresponding engine's MPEG-TS output.
[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Native sample error and digests](sample-quality.jsonl) · [Run metadata](metadata.json)

## Progressive regression check

The frame-picture interlace change preserves all Aerial hashes and frame
timings in five direct comparisons against `fe91779f` on the same input.
The median CPU time was 1,720 ms before and 1,710 ms after. Elapsed time
was 1,709 ms before and 1,694 ms after. Peak RSS was 29.5 and 29.6 MB.
[Process measurements](progressive-measurements.jsonl) · [Frame verification](progressive-validation.jsonl) ·
[Run metadata](progressive-metadata.json)

## Open cases

At this revision, `hhi_burst_422_short.bits`, `sony-ct3.bs` and `t.mpg`
required separately coded field pictures. The [field-picture comparison](../2026-12-06-mpeg2-fields/README.md)
covers both HHI and Sony CT3, and documents the invalid flags in `t.mpg`.
`mpeg2_field_encoding.ts` has an incomplete final transport packet.
`Closedcaption_rollup.m2v` starts with an open GOP and leading B-pictures
that refer to an unavailable picture before the file. Both decoders report
coded data errors on `test422.m2v` from FFmpeg Samples. MPEG-2 encoding remains open.

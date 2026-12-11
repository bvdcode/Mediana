# AV1 encoder reference on UVG and Xiph

[Encoding workloads](../../video-encoding.md) · [AV1 reports](../../reports-av1.md) ·
[Foreman reference](../2026-12-06-video-corpus/README.md#av1-preparation-and-encoder-reference)

The encoder reference is FFmpeg 6.1.1 with libaom, Main 8-bit 4:2:0 output,
`cpu-used 7`, `lag-in-frames 19` and CRF 32. Three fresh-process encodes per
source run on logical CPUs 0 and 6 of an Intel Core i5-12450H, with two
encoder threads. Separate cores run AV1 conformance and H.264 calibration.
The [single-core quantized comparison](../2026-12-10-av1-quantized-encode/README.md)
uses the same clips. The [lossless comparison](../2026-12-10-av1-lossless-encode/README.md)
covers the Mediana all-intra encoder at exact sample quality.

| Source | Pictures | CPU / elapsed / peak RSS | MP4 bytes | PSNR | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: |
| UVG Bosphorus 1080p30 | 120 | 49.785 s / 27.306 s / 337.9 MB | 1,424,433 | 42.010 dB | 0.967327 |
| Xiph Ducks Take Off 720p50 | 100 | 38.405 s / 21.296 s / 203.7 MB | 2,731,632 | 34.995 dB | 0.939951 |

The table shows medians. Each repetition produces identical compressed
bytes for its source. Independent decoding through FFmpeg checks every
picture against the Y4M source and confirms exact relative presentation
timestamps. Compressed video packet sizes are 1,423,093 and 2,730,360 bytes,
respectively. [Individual measurements, commands and fingerprints](measurements.jsonl)

## Reproduction

Use the [four-second Bosphorus preparation](../2026-12-06-av1-uvg/README.md)
and a two-second prefix of the original [Xiph Ducks Take Off Y4M](https://media.xiph.org/video/derf/y4m/ducks_take_off_420_720p50.y4m).
Convert the input framing to an explicit 8-bit 4:2:0 Y4M header without
changing the visible sample bytes.

```sh
ffmpeg -nostdin -v error -xerror -i ducks_take_off_420_720p50.y4m \
  -map 0:v:0 -an -frames:v 100 -pix_fmt yuv420p -f yuv4mpegpipe ducks-720p50-2s.y4m
taskset -c 0,6 ffmpeg -nostdin -nostats -v error -xerror -threads 1 -i input.y4m \
  -map 0:v:0 -an -threads 2 -g "$gop" -pix_fmt yuv420p -fps_mode passthrough \
  -c:v libaom-av1 -cpu-used 7 -lag-in-frames 19 -crf 32 -b:v 0 output.mp4
```

Set `gop` to 60 for Bosphorus and 100 for Ducks Take Off.

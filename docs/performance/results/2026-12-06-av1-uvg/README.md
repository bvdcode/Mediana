# UVG Bosphorus AV1 checks

The [UVG Bosphorus sequence](https://ultravideo.fi/dataset.html) is 1920 × 1080,
8-bit YUV 4:2:0 at 120 fps. Extract every fourth raw frame from source indices
0 through 479 into a progressive 30 fps Y4M with header
`YUV4MPEG2 W1920 H1080 F30:1 Ip A1:1 C420mpeg2`. The result is 120 frames
and four seconds. [Input hashes and sampling parameters](bosphorus-input.json).

Encode the video input for the decode check with FFmpeg 6.1.1 and libaom.

```sh
taskset -c 2,4 ffmpeg -nostdin -v error -i bosphorus-1080p30-4s.y4m \
  -map 0:v:0 -an -c:v libaom-av1 -threads 2 -cpu-used 7 -lag-in-frames 19 \
  -g 60 -crf 32 -b:v 0 -pix_fmt yuv420p bosphorus-av1-main8.mp4
```

The MP4 is 1,424,433 bytes with SHA-256
`d56cb17e2e6423c17adf6dd94a088b48f9dd895af0bc57f76111dc908d8cd647`.

## Complete decode verification

FFmpeg with libdav1d and libaom produced identical native YUV SHA-256
hashes for all 120 frames. Mediana `2522c6d7` (Linux x64 Native AOT) produced
the same frame count, presentation timestamps and durations. The native
sample hashes matched in 12 frames and differed in 108 frames. After the
edge reconstruction change in `47f6e165`, all 120 native frame hashes,
presentation timestamps and durations match the reference.

The first frame from `2522c6d7` was compared at reconstruction, after
deblocking and after CDEF. Before filtering, the luma plane matched exactly
and each chroma plane had 11 samples differing by one value. Deblocking
preserved those differences. After CDEF, 16 chroma samples still differed by one.

| First-frame CfL block origin in U/V | Luma origin | Different samples per chroma plane |
| --- | --- | ---: |
| (832, 528) | (1664, 1056) | 4 |
| (944, 528) | (1888, 1056) | 7 |

The affected 32 × 32 luma transforms extend to row 1088. The earlier decoder
clamped the luma extent for chroma-from-luma to row 1080 and used the final
reconstructed row pair for the remaining pairs. Computing the predictor with
the full luma transform from libdav1d reproduces the expected values for all
22 first-frame differences. The [AV1 residual syntax](https://aomediacodec.github.io/av1-spec/#residual-syntax)
sets the luma extent from the transform size, and the
[chroma-from-luma process](https://aomediacodec.github.io/av1-spec/#predict-chroma-from-luma-process)
uses that extent to calculate the mean. The decoder now reconstructs the
required luma samples beyond the coded grid. Bosphorus uses eight additional
luma rows, or 15,360 bytes per reconstructed picture. The in-loop filters
use the coded grid boundaries.

## Decoder performance

Mediana `47f6e165` used .NET 11 Native AOT for Linux x64. Five alternating
fresh-process pairs shared two physical P cores, logical CPUs 2 and 4 on
an Intel Core i5-12450H. FFmpeg 6.1.1 used libdav1d with two decoder threads
and one frame output thread. Inputs and temporary outputs were on RAM-backed
storage. Each timed command opened the MP4, decoded the complete track
and wrote native YUV SHA-256 records.

| Decoder | CPU (s) | Elapsed (s) | Peak RSS (MB) |
| --- | ---: | ---: | ---: |
| FFmpeg/libdav1d | 1.749 (1.731–1.753) | 1.118 (1.067–1.220) | 137.6 (137.0–138.1) |
| Mediana | 19.954 (19.845–20.033) | 19.954 (19.845–20.033) | 67.6 (64.6–69.9) |

All 373,248,000 decoded bytes and 120 frame timings matched in each pair.
Mediana used 11.4× the CPU time, 17.8× the elapsed time and 49% of peak RSS.

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Run metadata](metadata.json)

## Decoder profile

A separate Native AOT run sampled AV1 worker stacks with GDB at randomized
35–65 ms intervals. Of 380 AV1 stack observations, 200 had motion convolution
as the leaf. Debug line information placed 101 in the horizontal tap loop
and 65 in the vertical tap loop. The same run produced all 120 reference
frame hashes. [Stack sample counts](profile.json)

## Encode comparison

The four-second Y4M is also the input for a separate encoder workload.
The same output is reproduced in the [repeated libaom series](../2026-12-10-av1-encode-reference/README.md),
which adds process measurements and independent decoded quality checks.
The matched-quality Mediana encode remains open.

[Decode workload](../../video-av1.md#av1-decode-uvg-bosphorus) ·
[Encode workload](../../video-encoding.md#av1-encode-uvg-bosphorus)

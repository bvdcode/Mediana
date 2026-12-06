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
sample hashes matched in 12 frames and differed in 108 frames. The paired
decoder performance result is pending pixel-level agreement.

The first frame was compared at reconstruction, after deblocking and after
CDEF. Before filtering, the luma plane matched exactly and each chroma plane
had 11 samples differing by one value. Deblocking preserved those differences.
After CDEF, 16 chroma samples still differed by one.

| First-frame CfL block origin in U/V | Luma origin | Different samples per chroma plane |
| --- | --- | ---: |
| (832, 528) | (1664, 1056) | 4 |
| (944, 528) | (1888, 1056) | 7 |

The affected 32 × 32 luma transforms extend to row 1088. The current decoder
clamps the luma extent for chroma-from-luma to row 1080 and uses the final
reconstructed row pair for the remaining pairs. Computing the predictor with
the full luma transform from libdav1d reproduces the expected values for all
22 first-frame differences. The [AV1 residual syntax](https://aomediacodec.github.io/av1-spec/#residual-syntax)
sets the luma extent from the transform size, and the
[chroma-from-luma process](https://aomediacodec.github.io/av1-spec/#predict-chroma-from-luma-process)
uses that extent to calculate the mean. Later frame differences require
verification after correcting the first frame.

## Encode comparison

The four-second Y4M is also the input for a separate encoder workload.
The libaom command above establishes the candidate reference settings.
A repeated reference series and matched-quality Mediana encode remain open.

[Decode workload](../../video.md#av1-decode-uvg-bosphorus) ·
[Encode workload](../../video.md#av1-encode-uvg-bosphorus)

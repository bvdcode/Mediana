# Motion JPEG inverse transform and RGBA output

The JPEG inverse transform dequantizes each active coefficient once. Each
SIMD lane accumulates one output pixel in the same frequency order as the
scalar decoder. The vector width follows the .NET build target. Zero
coefficients and unused trailing rows are skipped. Full-size JPEG still
images and Motion JPEG share this path.

The decoder profile on Aerial recorded 1,572 stacks inside the JPEG codec
before the change. The inverse transform accounted for 900 leaf
observations. Sampling was separate from the timed runs.
[Baseline profile](profile-before.json)

## Inputs

- [Xiph Chimera Aerial](https://media.xiph.org/video/derf/Chimera/Netflix_Aerial_4096x2160_60fps_10bit_420.y4m)
  uses 180 1280 × 720 4:2:0 frames at 30 fps. Its AVI is identical to the
  [original Motion JPEG workload](../2026-12-06-video-formats/README.md#xiph-aerial-input-preparation).
- [Xiph Chimera Dancers](https://media.xiph.org/video/derf/Chimera/Netflix_Dancers_4096x2160_60fps_10bit_420.y4m)
  uses 48 960 × 540 4:2:2 frames at 24 fps.
- The in-repository 4:4:4 Matroska fixture exercises 12 complete 64 × 48 pictures.

The original Dancers Y4M has SHA-256
`32f7e1d9c595deeb99b8189a1de1faab04ed81c0a2765b46ce9b4ce5dd973eb0`.
Generate the AVI with FFmpeg 6.1.1.

```sh
ffmpeg -nostdin -v error -xerror -threads 1 -filter_threads 1 \
  -i Netflix_Dancers_4096x2160_60fps_10bit_420.y4m -map 0:v:0 -an -t 2 \
  -vf 'crop=3840:2160,scale=960:540:flags=area,fps=24,format=yuvj422p' \
  -c:v mjpeg -q:v 3 -threads 1 dancers-540p24-mjpeg.avi
```

## Before and after

Both Mediana builds are .NET 11 Linux x64 Native AOT with the default
instruction set. The decoded blocks use 128-bit packed double instructions
in the current binary. Five alternating fresh process pairs run on logical
CPUs 2 and 4 of an Intel Core i5-12450H. Input and output are RAM-backed.
The timed command opens the file, decodes every picture, writes native
RGBA frame hashes and disposes the session.

The baseline is `ba2ee0bb` and the current build is `c66520cd`. All 240
output hashes, timestamps and durations match in every repetition.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| Xiph Aerial 720p30 4:2:0 | 9,003.1 ms / 9,006.3 ms / 36.7 MB | 5,306.7 ms / 5,294.5 ms / 36.7 MB |
| Xiph Dancers 540p24 4:2:2 | 739.2 ms / 738.1 ms / 29.4 MB | 488.5 ms / 485.2 ms / 29.4 MB |
| Matroska 4:4:4 test fixture | 12.2 ms / 11.2 ms / 18.4 MB | 10.3 ms / 9.7 ms / 18.2 MB |

[Process measurements](before-after-measurements.jsonl) ·
[Frame verification](before-after-validation.jsonl) ·
[Builds, input hashes and commands](before-after-metadata.json)

## RGBA decode against FFmpeg

The reference upsamples the native chroma to 4:4:4 with a separate bilinear
filter before converting to full-range BT.601 RGBA. The filter uses a
half-luma-sample offset on the subsampled axes of the JPEG chroma grid.
FFmpeg 6.1.1 uses two decoder threads, one filter thread and one
raw output thread. These five pairs share the same CPU allowance.

| Input | FFmpeg CPU / elapsed / RSS | Mediana CPU / elapsed / RSS | RGB PSNR | Max RGB error |
| --- | ---: | ---: | ---: | ---: |
| Xiph Aerial 720p30 4:2:0 | 2,929.2 ms / 1,879.8 ms / 102.3 MB | 5,347.6 ms / 5,338.1 ms / 36.7 MB | 64.22 dB | 3 |
| Xiph Dancers 540p24 4:2:2 | 460.2 ms / 335.7 ms / 79.5 MB | 496.4 ms / 490.4 ms / 29.6 MB | 72.68 dB | 3 |

All presentation timestamps, frame sizes and durations match, and alpha
agrees exactly. An independent reconstruction from FFmpeg's native planar
YUV also uses centered bilinear interpolation and the full-range BT.601
equations. Its maximum errors across the two inputs are 3, 2 and 4 code
values in R, G and B respectively.

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Input hashes and commands](metadata.json) · [Ranges](ranges.csv) · [Sample errors](sample-quality.jsonl)

## Decoder profile after the change

The Aerial profile contains 873 decoder observations. The inverse transform
accounts for 255 leaves. The sample cursor and RGBA writer account for
351 leaves together, and Huffman decoding and entropy bit reads account for 160.
[Current profile](profile-after.json)

[Centered chroma reconstruction measured before and after](../2026-12-06-mjpeg-chroma/README.md)

## Encoder reference

The uncompressed Aerial input is full-range 8-bit 4:2:0, 1280 × 720 at
30 fps. Produce it from the 10-bit Y4M in the
[Aerial preparation](../2026-12-06-video-formats/README.md#xiph-aerial-input-preparation)
using `-filter_threads 2 -vf format=yuvj420p -f rawvideo`. The raw input
has SHA-256 `67c33c673c0f7308186763d67e425feb91dfc9e414b6c58405490cf8e96bf49c`.

Five reference encodes at FFmpeg quantizer 5 write identical
28,262,920-byte AVI files and yield 36.49 dB
native YUV PSNR across 180 independently decoded frames. The reference
median is 1,056.1 ms / 552.5 ms / 78.6 MB (CPU, elapsed and peak RSS).
The [paired encoder comparison](../2026-12-10-mjpeg-encode/README.md)
uses the same raw source for Mediana and FFmpeg.

[Reference encode runs](encode-reference.jsonl) · [Input, arguments and quality](encode-metadata.json)

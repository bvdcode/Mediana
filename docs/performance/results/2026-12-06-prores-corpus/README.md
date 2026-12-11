# ProRes 422 full decode

Five unmodified [FATE ProRes MOV files](https://fate-suite.ffmpeg.org/prores/)
exercise two interlaced frames each. The Proxy, LT, Standard and HQ inputs
have 1920 × 1080 pictures. The 720 × 576 `gray.mov` omits both color-difference
components in every slice. Compatible mode reconstructs neutral chroma and
reports a diagnostic. The field order and original presentation clock are retained.
[SMPTE RDD 36:2022](https://pub.smpte.org/doc/rdd36/20220909-pub/rdd36-2022.pdf)

A sixth input has all 180 progressive frames from the first six seconds of
[Xiph Chimera Aerial](https://media.xiph.org/video/derf/Chimera/Netflix_Aerial_4096x2160_60fps_10bit_420.y4m)
at 1280 × 720, 30 fps. Its preparation is shared with the
[AVI codec comparisons](../2026-12-06-video-formats/README.md#xiph-aerial-input-preparation).

## Complete decode against FFmpeg

Mediana `af0ddd05` uses .NET 11 Linux x64 Native AOT. FFmpeg 6.1.1
uses two decoder threads and one raw output thread. Five alternating fresh
process pairs share logical CPUs 2 and 4 of an Intel Core i5-12450H.
Both tools hash every complete native YUV422P10 frame to EOF. Input and
output are RAM-backed. Table cells show median CPU time, elapsed time and
peak resident memory in decimal MB.

| Input | FFmpeg CPU / elapsed / RSS | Mediana CPU / elapsed / RSS | Frames | Output check |
| --- | ---: | ---: | ---: | --- |
| FATE ProRes Proxy 1080i | 96.5 ms / 91.0 ms / 84.7 MB | 41.5 ms / 41.3 ms / 26.5 MB | 2 | 2 frames with matching clocks. Native YUV PSNR 84.42 dB, max error 4 |
| FATE ProRes LT 1080i | 96.6 ms / 92.2 ms / 84.1 MB | 42.6 ms / 42.4 ms / 26.5 MB | 2 | 2 frames with matching clocks. Native YUV PSNR 89.74 dB, max error 1 |
| FATE ProRes Standard 1080i | 95.5 ms / 91.7 ms / 84.2 MB | 42.6 ms / 42.5 ms / 26.5 MB | 2 | 2 frames with matching clocks. Native YUV PSNR 94.18 dB, max error 1 |
| FATE ProRes HQ 1080i | 95.4 ms / 93.0 ms / 84.5 MB | 42.9 ms / 42.4 ms / 26.6 MB | 2 | 2 frames with matching clocks. Native YUV PSNR 105.96 dB, max error 1 |
| FATE ProRes grayscale 576i | 47.9 ms / 47.3 ms / 59.6 MB | 21.9 ms / 21.8 ms / 20.1 MB | 2 | 2 frames with matching clocks. Native YUV PSNR 63.12 dB, max error 1 |
| Xiph Aerial ProRes Standard 720p30 | 3,068.1 ms / 2,131.7 ms / 107.2 MB | 6,068.4 ms / 6,063.0 ms / 32.1 MB | 180 | 180 frames with matching clocks. Native YUV PSNR 75.59 dB, max error 1 |

[Process measurements](measurements.jsonl) · [Ranges](ranges.csv) · [Frame verification](validation.jsonl) ·
[Raw sample errors and digests](sample-quality.jsonl) · [Input hashes and commands](metadata.json)

FFmpeg's narrower clipping range is 4 through 1019 for these 10-bit
planes. The raw sample report includes errors before and after applying
that range. Grayscale chroma is 512 in Mediana and 511 in FFmpeg 6.1.1.

## Existing color paths

All native frame hashes and timings agree with Mediana `08555dc1` over
five pairs per workload. Both builds use the same CPU affinity and output.
Each cell shows median CPU time, elapsed time and peak RSS.

| Input | Before | After |
| --- | ---: | ---: |
| FATE ProRes Standard 1080i | 41.9 ms / 41.7 ms / 26.5 MB | 41.9 ms / 42.2 ms / 26.6 MB |
| Xiph Aerial ProRes Standard 720p30 | 5,997.2 ms / 5,987.2 ms / 31.7 MB | 6,049.0 ms / 6,039.3 ms / 31.7 MB |

[Process measurements](regression-measurements.jsonl) · [Frame verification](regression-validation.jsonl) · [Run metadata](regression-metadata.json)

## Encoder reference

The prepared 180-frame Aerial Y4M has SHA-256
`7e8112d8c04bc5e8b02b8e4fb4b893fa93f23ea1b25a71c6ef77f3c3f5995ce6`. Encode the decoder's Aerial input as follows.

```sh
taskset -c 2,4 ffmpeg -nostdin -v error -xerror -i aerial-720p30-422p10.y4m \
  -map 0:v:0 -an -c:v prores_ks -profile:v 2 -threads 2 -pix_fmt yuv422p10le \
  aerial-720p30-prores.mov
```

Five fresh reference encodes produce identical 56,880,779-byte MOV files at
75.84 Mbit/s including the container. FFmpeg-decoded 10-bit YUV compared
with the prepared source gives 40.64 dB PSNR across all 180 frames.
Reference medians are 27,639.8 ms / 13,937.2 ms / 85.7 MB (CPU, elapsed and peak RSS).
[Paired results with Mediana ProRes encoding](../2026-12-10-prores-encode/README.md)
use the same Aerial reference and add Xiph Dancers.

[Reference encode runs](encode-reference.jsonl) · [Input, arguments and quality](encode-metadata.json)

## Decoder profile

A separate Native AOT debugger run on Aerial recorded 1,048 stacks inside
the ProRes decoder. Inverse transform and its dot products accounted for
510 leaf observations. The bit reader and symbol decoder accounted for 408.
The timed runs did not use the debugger. [Profile counts](profile.json)

[Buffered coefficient reads measured before and after](../2026-12-06-prores-bit-window/README.md)

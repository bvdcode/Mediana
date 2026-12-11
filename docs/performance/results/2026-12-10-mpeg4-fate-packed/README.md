# Complete packed Xvid AVI decoding on FATE

[MPEG video workloads](../../video-mpeg.md) · [MPEG-4 Visual AVI corpus](../2026-12-06-mpeg4-avi/README.md)

The original [FATE packed Xvid AVI](https://fate-suite.ffmpeg.org/mpeg4/packed_bframes.avi)
contains 16 coded pictures across 15 AVI video packets. Its last packet contains
both a P picture and the final coded B picture, with no following AVI packet.
The B picture is displayed before the last P picture. FFmpeg 6.1.1 direct AVI
decoding produces the other 15 pictures. Stream-copying through
`mpeg4_unpack_bframes` to AVI also produces those same 15 on decode. Stream
copy to elementary M4V preserves all 16 when decoded by FFmpeg.
[FFmpeg MPEG-4 Visual bitstream filter](https://ffmpeg.org/ffmpeg-bitstream-filters.html#mpeg4_005funpack_005fbframes)

Mediana opens the original AVI and outputs all 16 pictures. Presentation times
and durations agree with the M4V reference for every picture, including the
B picture at display index 14 (zero-based). PSNR across all YUV samples is
68.07 dB and the maximum difference is two codes. The final coded B picture
alone achieves 66.64 dB with the same maximum difference.

## Process results

Five fresh-process pairs alternate order on logical CPU 2 of an Intel Core
i5-12450H. Mediana uses .NET 11 Linux x64 Native AOT at `df6906d5` and hashes
the visible YUV 4:2:0 planes directly from the AVI. The FFmpeg 6.1.1 reference
starts from the same AVI and includes both the elementary stream copy and
one-thread decode to rawvideo frame hashes. The two FFmpeg stages run
sequentially. Peak RSS is the maximum child peak for the reference command.
All five output pairs reproduce the verified hashes. Values are medians.

| Complete operation | CPU ms | Elapsed ms | Peak RSS MB |
| --- | ---: | ---: | ---: |
| FFmpeg with M4V stream copy | 77.28 | 78.44 | 56.72 |
| Mediana | 18.98 | 19.54 | 20.71 |

[Timings](measurements.jsonl) · [Frame timing and hash validation](validation.jsonl) ·
[Decoded sample errors and identities](sample-quality.json) · [Inputs and run metadata](metadata.json)

## Reproduction

Run this reference wrapper with the original AVI and the framehash destination.

```sh
#!/bin/bash
set -euo pipefail
input=$1
output=$2
intermediate="$output.m4v"
trap 'rm -f -- "$intermediate"' EXIT
ffmpeg -nostdin -v error -xerror -threads 1 -i "$input" -map 0:v:0 -an -c:v copy -f m4v "$intermediate"
ffmpeg -nostdin -v error -xerror -threads 1 -f m4v -i "$intermediate" -map 0:v:0 -an -c:v rawvideo \
  -pix_fmt yuv420p -fps_mode passthrough -threads 1 -f framehash -hash sha256 "$output"
```

Run `Mediana.OperationComparison video-corpus packed_bframes.avi mediana.framehash 0`
for the corresponding Mediana command. For a numerical comparison, use
`video-corpus-yuv` for the Mediana output and replace `-f framehash -hash sha256`
with `-f rawvideo` in the final reference command. Compare visible plane samples
in display order.

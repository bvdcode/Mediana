# MPEG-4 Visual AVI corpus

Mediana `73d8ea13` uses .NET 11 Linux x64 Native AOT. FFmpeg 6.1.1 uses
two decoder threads and one output thread. Five fresh-process pairs alternate
execution order on logical CPUs 2 and 4 of an Intel Core i5-12450H. Inputs and
framehash outputs are RAM-backed. Each run opens the complete original AVI,
decodes its video and hashes the visible YUV 4:2:0 planes.

## Complete AVI decoding

| Original input | Frames | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | YUV PSNR / max error |
| --- | ---: | ---: | ---: | ---: |
| [DivX 6.0 quarter-pixel, 640 × 480](https://samples.ffmpeg.org/V-codecs/DX50-DivX5/divx61/divx.6.0-qpel.avi) | 280 | 445.8 ms / 380.0 ms / 61.3 MB | 289.6 ms / 270.0 ms / 22.7 MB | 55.33 dB / 3 |
| [Xvid with MP3, 704 × 320](https://samples.ffmpeg.org/archive/all/avi%2Bmpeg4%2Bmp3%2B%2Bclip.mpg.xvid%2Bmp3.avi) | 591 | 677.5 ms / 567.4 ms / 60.0 MB | 409.4 ms / 368.1 ms / 23.7 MB | 62.86 dB / 6 |
| [Packed Xvid, 544 × 304](https://samples.ffmpeg.org/ffmpeg-bugs/roundup/issue1652/packed_bitstream_framedrop.avi) | 265 | 269.3 ms / 216.2 ms / 59.3 MB | 216.9 ms / 197.9 ms / 21.6 MB | 63.21 dB / 5 |

The framehash results retain the original clocks. FFmpeg starts one frame
period later on all three files. After subtracting each start PTS, the two
Xvid series agree exactly in PTS and durations. DivX retains the coded VOP
clock and differs by at most two 1/30000-second ticks. Two of its display
durations differ by one tick. Full sample comparison uses presentation order.

DivX 6.0 and 6.6.1 use an aligned `0x7F` stuffing byte after their uncoded
packed placeholders. Build `f285d3a6` rejects the first such placeholder.
After the change, the two existing Xvid sequences retain identical output
and clocks across three before-and-after pairs. Median CPU is 407.6 → 401.0 ms
on the 591-picture input and 214.2 → 216.0 ms on the 265-picture input.
[Early MPEG-4 Visual alignment syntax, §5.2.1](https://home.mit.bme.hu/~szanto/education/mpeg/14496-2.pdf#page=28)

[Measurements](measurements.jsonl) · [Frame comparison](validation.jsonl) ·
[Inputs and commands](metadata.json) · [Full sample comparison](sample-quality.jsonl)

[Regression measurements](regression-measurements.jsonl) · [Exact output checks](regression-validation.jsonl) ·
[Regression commands](regression-metadata.json)

## Final packed pictures

[FATE packed Xvid](https://fate-suite.ffmpeg.org/mpeg4/packed_bframes.avi)
and [DivX 6.6.1](https://samples.ffmpeg.org/V-codecs/DX50-DivX5/divx61/divx.6.6.1-qpel.avi)
contain 16 and 281 coded VOPs. Mediana returns every coded picture from the
original AVIs. Direct FFmpeg AVI decoding produces 15 and 280 pictures.
FFmpeg returns the complete sequences after stream copy to elementary video.

```sh
ffmpeg -nostdin -v error -xerror -i input.avi -map 0:v:0 -an -c:v copy -f m4v reference.m4v
ffmpeg -nostdin -v error -xerror -threads 2 -f m4v -i reference.m4v \
  -map 0:v:0 -an -pix_fmt yuv420p -fps_mode passthrough -threads 1 -f rawvideo reference.yuv
```

FATE achieves 68.07 dB YUV PSNR with a maximum difference of two sample codes.
DivX 6.6.1 reaches 51.67 dB with a maximum difference of seven luma codes.
Both elementary-stream comparisons use all displayed pictures in order.
[Paired FATE measurements and verification of the last coded B picture](../2026-12-10-mpeg4-fate-packed/README.md)

## Encoding reference

FFmpeg's MPEG-4 Visual encoder processes all 300 frames of
[Xiph Foreman CIF](https://media.xiph.org/video/derf/y4m/foreman_cif.y4m)
with two B pictures, quarter-pixel motion and `-q:v 5`. Five runs produce
identical 1,120,264-byte AVIs at 37.92 dB decoded YUV PSNR. Median CPU is
1.975 s, elapsed 1.191 s and peak RSS 58.7 MB. Mediana's MPEG-4 Visual
encoder is planned.
[Encoder measurements](encode-reference.jsonl) · [Commands and input](encode-metadata.json)

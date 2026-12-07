# Timed container previews

The three inputs contain 35 synthetic 64×48 frames at 25 fps. Every reference
contains the 26th displayed 8-bit YUV 4:2:0 frame, at one second elapsed.
The MPEG files carry a nonzero starting presentation timestamp and use B pictures.
The ASF preview reads sequentially because its container reader has no index.

```sh
ffmpeg -f lavfi -i testsrc2=size=64x48:rate=25:duration=1.4 -an \
  -c:v mpeg2video -threads 1 -bf 2 -g 12 -q:v 3 -f mpeg timed-mpeg2.mpg
ffmpeg -f lavfi -i testsrc2=size=64x48:rate=25:duration=1.4 -an \
  -c:v libx264 -pix_fmt yuv420p -threads 1 -bf 2 -g 25 -f mpegts timed-annexb.ts
ffmpeg -f lavfi -i testsrc2=size=64x48:rate=25:duration=1.4 -an \
  -c:v wmv2 -threads 1 -g 25 -q:v 3 -f asf timed-linear.wmv
ffmpeg -i timed-mpeg2.mpg -ss 1 -frames:v 1 -an -pix_fmt yuv420p -f rawvideo timed-mpeg2.yuv
ffmpeg -i timed-annexb.ts -ss 1 -frames:v 1 -an -pix_fmt yuv420p -f rawvideo timed-annexb.yuv
ffmpeg -i timed-linear.wmv -ss 1 -frames:v 1 -an -pix_fmt yuv420p -f rawvideo timed-linear.yuv
```

`mpeg2-422.ts` contains eight progressive 64×48 pictures, including B and P
pictures. The reference covers every sample from all three native planes.
The elementary variant carries the same video and is read through a source
that returns one byte per call.

```sh
ffmpeg -f lavfi -i testsrc2=size=64x48:rate=25:duration=0.32 -an \
  -c:v mpeg2video -threads 1 -bf 2 -g 8 -q:v 3 -pix_fmt yuv422p -profile:v 0 \
  -f mpegts mpeg2-422.ts
ffmpeg -i mpeg2-422.ts -map 0:v:0 -c:v copy -f mpeg2video mpeg2-422.m2v
ffmpeg -threads 1 -i mpeg2-422.ts -map 0:v:0 -pix_fmt yuv422p -fps_mode passthrough \
  -threads 1 -f rawvideo - | gzip -n -9 > mpeg2-422.yuv.gz
```

`mpeg2-422-interlaced.m2v` contains eight 96×64 frame pictures, each built
from top and bottom fields sampled at different times.

```sh
ffmpeg -f lavfi -i testsrc2=size=96x64:rate=50:duration=0.32 -an \
  -vf 'tinterlace=mode=interleave_top,format=yuv422p' -c:v mpeg2video \
  -threads 1 -bf 2 -g 8 -q:v 3 -flags +ildct+ilme -top 1 -alternate_scan 1 \
  -profile:v 0 -f mpeg2video mpeg2-422-interlaced.m2v
ffmpeg -threads 1 -i mpeg2-422-interlaced.m2v -map 0:v:0 -pix_fmt yuv422p \
  -fps_mode passthrough -threads 1 -f rawvideo - | gzip -n -9 > mpeg2-422-interlaced.yuv.gz
```

`mpeg2-field-pairs.m2v` is a synthetic 16×32 MPEG-2 Main sequence at 25 Hz.
The first pair has an I top field and P bottom field predicted from it with
zero motion. The second has distinct I fields in bottom-first order. The
last picture is progressive with its first field repeated. All intra blocks
use DC coefficients only. FFmpeg 6.1.1 decodes the three surfaces to native
`yuv420p` SHA-256 `ec2fe50a5a869c87bae5d98353d97a0f9e72d4db16a73c3fa555bb718b4d3684`.

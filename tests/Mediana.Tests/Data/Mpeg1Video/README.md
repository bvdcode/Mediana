# MPEG-1 Video fixture

The program stream contains 30 MPEG-1 I, P and B pictures, including open GOPs, and a separate MP2 audio track. The elementary and transport streams carry the same pictures. The gzip file contains FFmpeg's visible planes in presentation order.

```sh
ffmpeg -f lavfi -i testsrc2=size=64x48:rate=25 -f lavfi -i sine=frequency=440:sample_rate=44100 \
  -t 1.2 -c:v mpeg1video -g 12 -bf 2 -q:v 4 -c:a mp2 -b:a 128k -f mpeg ipb.mpg
ffmpeg -i ipb.mpg -map 0:v -c copy -f mpeg1video ipb.m1v
ffmpeg -i ipb.mpg -map 0 -c copy -f mpegts ipb.ts
ffmpeg -i ipb.mpg -map 0:v -pix_fmt yuv420p -fps_mode passthrough -f rawvideo ipb.yuv
gzip -n ipb.yuv
```

`avc-mpeg-layer-ii.mp4` multiplexes MPEG Layer II as stream 0 and copies the
H.264 video from `avc-weighted.mp4` as stream 1.

```sh
ffmpeg -i avc-weighted.mp4 -f lavfi -i 'sine=frequency=440:sample_rate=48000:duration=1.2' \
  -map 1:a:0 -map 0:v:0 -c:v copy -c:a mp2 -b:a 64k -strict unofficial \
  -map_metadata -1 -fflags +bitexact avc-mpeg-layer-ii.mp4
```

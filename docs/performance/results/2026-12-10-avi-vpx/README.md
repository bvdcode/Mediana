# VP8 and VP9 decoding in AVI

[AVI input](../../../avi.md) · [VP8 and VP9 performance](../../video-vpx.md) ·
[AVI FourCC mappings](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavformat/riff.c)

The AVI reader maps VP80 and VP90 to the existing complete-access-unit
representations. Variable-size chunks keep the original stream indices
and AVI presentation clock. The decoder uses the same packet API as
for IVF and WebM. The 44 AVI tests pass, including index clocks and
empty video chunks for both FourCCs.

## Native AOT measurements

Three alternating fresh-process runs use logical CPU 2 on an Intel Core
i5-12450H. Mediana `3eb69deb` uses Linux x64 .NET 11 Native AOT. FFmpeg 6.1.1
uses one libvpx decode thread and one rawvideo output thread. The
comparison times complete decode and frame hashing of video stream zero.
The original VP8 clip spans 27.52 seconds. All
1,663 native YUV hashes, PTS and durations match.

| Input | Encoded input bytes | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| Original FFmpeg Samples VP80, 1360×768 at 60 fps | 772,500 | 1,651 | 8.834 s / 8.835 s / 80.7 MB | 7.322 s / 8.126 s / 34.9 MB |
| Independently encoded VP90, 96×64 at 12 fps | 13,786 | 12 | 0.034 s / 0.035 s / 55.8 MB | 0.010 s / 0.011 s / 18.9 MB |

The earlier Mediana build rejects the original file when selecting a
decoder for `avi.VP80`. Both commands use the published file directly.
[Original VP80 AVI](https://samples.ffmpeg.org/A-codecs/vorbis/vp8OggVorbis1.avi)

The VP90 fixture uses FFmpeg 6.1.1 and this command.

```sh
ffmpeg -f lavfi -i 'testsrc2=size=96x64:rate=12:duration=1' \
  -c:v libvpx-vp9 -pix_fmt yuv420p -g 6 -lag-in-frames 0 -threads 1 \
  -deadline good -cpu-used 4 -fflags +bitexact opaque-vp9.avi
```

[Measurements](measurements.jsonl) · [Output validation](validation.jsonl) ·
[Input fingerprints and commands](metadata.json)

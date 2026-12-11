# Sustained AV1 Main 10 decoding on Netflix Dinner Scene

[AV1 decode workloads](../../video-av1.md) · [AV1 reports](../../reports-av1.md)

The 20-second MP4 contains 600 AV1 Main-profile 4:2:0 10-bit pictures at
1280×720 and 30 fps. The input is encoded with libaom from the full 20-second
[Xiph Derf Netflix Dinner Scene source](https://media.xiph.org/video/derf/Chimera/Netflix_DinnerScene_4096x2160_60fps_10bit_420.y4m).
The source is a 4096×2160, 60 fps, 10-bit Y4M with SHA-256
`97eebac4d8e66b9979b87de65c92cd0a14ad6f5470169f931663bafda93a7f9c`.
The compressed input SHA-256 is
`645671f610676067208e9a5abb0b135330f4f59a9330a2411ef670568d9ba9cc`.

## Results

All 600 decoded native 10-bit frame hashes, presentation timestamps and frame
durations match FFmpeg/libdav1d in all three repetitions. Both implementations
open the full MP4, decode the video track to EOF and write whole-frame records.
The fresh processes alternate order on logical CPU 2 of an Intel Core
i5-12450H. FFmpeg uses one decode thread and one rawvideo output thread.
Mediana `df6906d5` uses .NET 11 Linux x64 Native AOT. Values are medians.

| Decoder | CPU s | Elapsed s | Peak RSS MB |
| --- | ---: | ---: | ---: |
| FFmpeg / libdav1d | 6.448 | 6.634 | 108.2 |
| Mediana | 14.857 | 14.860 | 57.8 |

[Process measurements](measurements.jsonl) · [Full-frame validation](validation.jsonl) ·
[Run metadata and commands](metadata.json)

## Reproduction

```sh
ffmpeg -nostdin -v error -xerror -threads 1 -filter_threads 1 \
  -i Netflix_DinnerScene_4096x2160_60fps_10bit_420.y4m -map 0:v:0 -an \
  -vf 'fps=30,crop=3840:2160:128:0,scale=1280:720:flags=area,setsar=1' \
  -frames:v 600 -c:v libaom-av1 -threads 1 -cpu-used 8 -row-mt 0 \
  -lag-in-frames 0 -g 120 -crf 34 -b:v 0 -pix_fmt yuv420p10le \
  -movflags +faststart netflix-dinner-scene-av1-main10.mp4
```

Use the [comparison manifest and source fingerprint](metadata.json) with the
Linux comparison runner. Keep native `yuv420p10le` when writing frame hashes.

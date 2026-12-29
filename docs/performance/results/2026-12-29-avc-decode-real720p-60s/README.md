# H.264 decoding on a real 720p video

This comparison decodes the first 60 seconds of a real 1280x720 H.264 MP4 at 24 fps. Both engines write native YUV420P frames for byte-level validation.

| Engine | CPU | Elapsed | Peak RSS | Raw YUV bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1 native H.264 | 3.919 s | 4.160 s | 70.0 MiB | 1,992,038,400 |
| Mediana | 8.177 s | 8.862 s | 37.2 MiB | 1,992,038,400 |

All 1,441 frames produced the same SHA-256 `1ae555fcff80cdedd1f41a1d1b9aa86aadcb23884b1e11305d6c1ab5191d2bca`. The maximum absolute sample error and RMSE were both zero. On this real-video fixture Mediana used 46.8% less peak RSS, while FFmpeg was 2.13 times faster by elapsed time and 2.09 times faster by CPU time.

The raw per-process counters and output hashes are in [measurements.jsonl](measurements.jsonl). The complete byte comparison is in [validation.jsonl](validation.jsonl), and the input and method metadata are in [metadata.json](metadata.json).

## Reproduction

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release -r linux-x64 --self-contained true --no-restore -p:UseSharedCompilation=false \
  -o artifacts/comparison/operations
Mediana.OperationComparison video-corpus-yuv h264-real720p-60s.mp4 decoded.yuv 0
ffmpeg -nostdin -v error -xerror -threads 1 -i h264-real720p-60s.mp4 \
  -map 0:v:0 -an -c:v rawvideo -pix_fmt yuv420p -threads 1 \
  -fps_mode passthrough -f rawvideo reference.yuv
cmp decoded.yuv reference.yuv
```

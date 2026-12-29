# AV1 decoding on a 20-second real-video fixture

This comparison decodes 600 AV1 Main frames at 720x404 and 30 fps. The input is the existing 60-frame real-video fixture repeated ten times with stream copy, so the longer run exercises sustained decoding without introducing a new encoded source. Both engines write native YUV420P frames for byte-level validation.

| Engine | CPU | Elapsed | Peak RSS | Raw YUV bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1/libdav1d | 0.462 s | 0.530 s | 55.8 MiB | 261,792,000 |
| Mediana | 3.640 s | 3.814 s | 24.8 MiB | 261,792,000 |

All 600 frames produced the same SHA-256 `31b9908b9dac69f1817c1854cd4a99fdd8d58ef3ea5593c0768601df043ee45d`. The maximum absolute sample error and RMSE were both zero. On this sustained fixture Mediana used 55.7% less peak RSS, while FFmpeg was 7.20 times faster by elapsed time and 7.87 times faster by CPU time. This is a repeated 720x404 fixture and does not establish a general AV1 decoder performance result.

The raw per-process counters and output hashes are in [measurements.jsonl](measurements.jsonl). The complete byte comparison is in [validation.jsonl](validation.jsonl), and the input and method metadata are in [metadata.json](metadata.json).

## Reproduction

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release -r linux-x64 --self-contained true --no-restore -p:UseSharedCompilation=false \
  -o artifacts/comparison/operations
Mediana.OperationComparison video-corpus-yuv av1-real720p-loop20s.mp4 decoded.yuv 0
ffmpeg -nostdin -v error -xerror -threads 1 -i av1-real720p-loop20s.mp4 \
  -map 0:v:0 -an -c:v rawvideo -pix_fmt yuv420p -threads 1 \
  -fps_mode passthrough -f rawvideo reference.yuv
cmp decoded.yuv reference.yuv
```

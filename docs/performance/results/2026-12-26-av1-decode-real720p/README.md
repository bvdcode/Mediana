# AV1 decoding on real 720x404 video

This comparison decodes all 60 frames of an AV1 Main MP4 created from the real
30 fps `real-720p.y4m` source. Both engines write native YUV420P frames so the
outputs can be compared byte for byte.

| Engine | CPU | Elapsed | Peak RSS | Raw YUV bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1/libdav1d | 0.068 s | 0.095 s | 54.4 MiB | 26,179,200 |
| Mediana | 0.282 s | 0.312 s | 22.6 MiB | 26,179,200 |

All 60 frames produced the same SHA-256
`ce7d3631d4331e2327f5f72abd6a49636aa86ebadfed8950990394347b2b14fb`. The
maximum absolute sample error and RMSE were both zero. On this fixture Mediana
used 58.4% less peak RSS, while FFmpeg was 4.20 times faster by elapsed time
and 4.12 times faster by CPU time. This is one 720x404 AV1 fixture and does not
establish a general decoder performance result.

The raw per-process counters and output hashes are in `measurements.jsonl`.
The complete byte comparison is in `validation.jsonl`, and the input and
method metadata are in `metadata.json`.

## Reproduction

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \\
  -c Release -r linux-x64 -o artifacts/comparison/operations -p:PublishAot=true
Mediana.OperationComparison video-corpus-yuv av1-real720p-reference.mp4 decoded.yuv 0
ffmpeg -nostdin -v error -xerror -threads 1 -i av1-real720p-reference.mp4 \\
  -map 0:v:0 -an -c:v rawvideo -pix_fmt yuv420p -threads 1 \\
  -fps_mode passthrough -f rawvideo reference.yuv
cmp decoded.yuv reference.yuv
```

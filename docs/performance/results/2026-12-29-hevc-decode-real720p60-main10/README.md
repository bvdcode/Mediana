# HEVC Main 10 decoding on a real-derived 1080p track

This comparison decodes a 60-second 1920×1080 HEVC Main 10 MP4 fixture at 50 fps to native YUV420P10LE pixels. Both engines decode 3,000 frames and produce the same MD5 digest without writing the 18 GiB raw output to disk.

| Engine | CPU | Elapsed | Peak RSS | Frames |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 77.633 s | 81.703 s | 136.2 MiB | 3,000 |
| Mediana managed Release | 166.845 s | 169.956 s | 177.3 MiB | 3,000 |

All visible native YUV420P10LE bytes match by MD5. Mediana is 30.1% higher peak RSS, 114.9% higher CPU time and 108.0% higher elapsed time on this fixture. The Mediana measurement uses the managed .NET 11 Release consumer, so it is a decoder and managed-runtime comparison rather than a Native AOT comparison.

The raw per-process counters and output digests are in [measurements.jsonl](measurements.jsonl). The pixel validation is in [validation.jsonl](validation.jsonl), and the input and method metadata are in [metadata.json](metadata.json).

## Reproduction

```sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release --no-restore -m:1 -nr:false -p:UseSharedCompilation=false
DOTNET_ROOT=/home/kasm-user/.local/opt/dotnet \
  benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison \
  video-corpus-yuv-md5 hevc-main10-real60.mp4 mediana.md5 0
ffmpeg -nostdin -v error -xerror -threads 1 -i hevc-main10-real60.mp4 \
  -map 0:v:0 -pix_fmt yuv420p10le -f md5 ffmpeg.md5
```

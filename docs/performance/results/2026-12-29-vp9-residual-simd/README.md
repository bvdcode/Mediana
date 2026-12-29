# VP9 residual reconstruction SIMD

This comparison measures the VP9 8-bit residual reconstruction change in
`b270653c` against its parent on the complete 60-second 1280×720 Profile 0
WebM corpus. The optimized path adds four 8-bit samples and clamps them with
SSE2, while high-bit-depth and non-x86 paths keep the generic implementation.

Five fresh Mediana processes for each build were pinned to logical CPUs 2 and
4. Three fresh FFmpeg 6.1.1 processes used one output thread. The filesystem
cache was warm and every run decoded all 1,440 pictures.

| Engine / build | CPU | Elapsed | Peak RSS | Managed allocations |
| --- | ---: | ---: | ---: | ---: |
| Mediana parent (`b270653c^`) | 13.685 s | 13.018 s | 74.4 MB | 25.8 MB |
| Mediana optimized (`b270653c`) | 13.549 s | 13.054 s | 74.8 MB | 26.0 MB |
| FFmpeg 6.1.1 VP9 | 9.060 s | 5.255 s | 73.4 MB | not collected |

The SIMD path reduced Mediana CPU time by 0.99%. Elapsed time increased by
0.28%, peak RSS by 0.57% and managed allocations by 0.75% in this series. The
change therefore preserves the result and gives a small CPU benefit, but it is
not a broad elapsed-time improvement on this workload. Mediana used 1.02 times
the reference peak RSS, 1.50 times the reference CPU time and 2.48 times the
reference elapsed time.

All 1,440 frame hashes matched between the parent and optimized Mediana builds.
The optimized output also matched FFmpeg's decoded frame hashes exactly. The
maximum normalized timestamp difference was 0.960 microseconds and the maximum
duration difference was 0.001 microseconds.

Raw counters are in [measurements.jsonl](measurements.jsonl), validation is in
[validation.jsonl](validation.jsonl), and the commands and input identity are
in [metadata.json](metadata.json).

## Reproduction

```sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \\
  -c Release --no-restore -m:1 -nr:false -p:UseSharedCompilation=false
DOTNET_PROCESSOR_COUNT=2 taskset -c 2,4 \\
  dotnet benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison.dll \\
  video-corpus vp9-720p-60s.webm output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 2 -copyts -noautorotate \\
  -i vp9-720p-60s.webm -map 0:0 -an -sn -dn -c:v rawvideo \\
  -pix_fmt yuv420p -fps_mode passthrough -threads 1 -f framehash \\
  -hash sha256 reference.framehash
```

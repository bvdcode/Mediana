# VP9 boolean reader refill

This comparison decodes all 1,440 frames of the 1280x720 VP9 Profile 0 WebM
input. The boolean arithmetic reader keeps the existing probability-128 fast
path and now consumes a partially used byte cache without `Math.Min` on the
common refill path. The remaining bits are masked explicitly when a refill
crosses a byte boundary.

Five fresh Release JIT Mediana processes were used for the optimized build on
logical CPU 0. The baseline is the immediately preceding build with the
probability-128 fast path, and the FFmpeg reference is reused from the exact
input VP9 corpus comparison.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 14.531 s | 14.652 s | 71.2 MiB |
| Mediana optimized | 14.267 s | 14.280 s | 70.5 MiB |
| FFmpeg 6.1.1 / libvpx | 9.126 s | 5.680 s | 70.0 MiB |

The refill change reduced median Mediana CPU time by 1.81% and elapsed time by
2.54% versus the preceding build. All 1,440 output frame hashes match the
baseline in every repetition. The combined improvement from the two boolean
reader changes is 5.86% in CPU time and 6.16% in elapsed time relative to the
pre-optimization VP9 reader measurement.

Raw counters are in [measurements.jsonl](measurements.jsonl), validation is in
[validation.jsonl](validation.jsonl), and the input identity is in
[metadata.json](metadata.json).

## Reproduction

~~~sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj -c Release --no-restore -p:UseSharedCompilation=false
taskset -c 0 dotnet benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison.dll video-corpus vp9-720p-60s.webm output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 2 -copyts -noautorotate -i vp9-720p-60s.webm -map 0:0 -an -sn -dn -c:v rawvideo -pix_fmt yuv420p -fps_mode passthrough -threads 1 -f framehash -hash sha256 reference.framehash
~~~

# VP8 split motion decoding

This comparison decodes all 1,440 frames of the 1280x720 VP8 Profile 0 WebM
input. VP8 split-motion decoding now uses a precomputed offset table for each
partition. The reader no longer scans the complete 16-entry partition map for
every motion group.

Five fresh Release JIT Mediana processes were used for each build on logical
CPU 0. The baseline is `origin/develop` before the split-motion change. The
FFmpeg reference is the existing one-thread measurement for the exact input.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 4.490 s | 7.404 s | 66.9 MiB |
| Mediana optimized | 4.044 s | 5.723 s | 67.7 MiB |
| FFmpeg 6.1.1 VP8 decoder | 5.999 s | 6.019 s | 66.8 MiB |

The precomputed split offsets reduced median Mediana CPU time by 9.94% and
elapsed time by 22.70% in this series. Peak RSS increased by 1.11%. All 1,440
frame hashes match the baseline in every repetition.

Raw counters are in [measurements.jsonl](measurements.jsonl), validation is in
[validation.jsonl](validation.jsonl), and the input identity and commands are
in [metadata.json](metadata.json).

## Reproduction

~~~sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj -c Release --no-restore -p:UseSharedCompilation=false
taskset -c 0 dotnet benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison.dll video-corpus vp8-720p-60s.webm output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 1 -copyts -noautorotate -i vp8-720p-60s.webm -map 0:0 -an -sn -dn -c:v rawvideo -pix_fmt yuv420p -fps_mode passthrough -threads 1 -f framehash -hash sha256 reference.framehash
~~~

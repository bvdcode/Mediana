# AV1 loop-filter boundary helper

This comparison decodes all 600 frames of the 1280x720 AV1 Main 10 Dinner
Scene input. The loop-filter scan now delegates the transform-boundary and
skip-block eligibility check to a pure helper. The main pass consequently
contains the block-level decisions and filter application in separate steps.

Three fresh Release JIT Mediana processes were used for each build on one
logical CPU. FFmpeg ran in three fresh one-thread processes.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 13.020 s | 13.060 s | 91.8 MiB |
| Mediana optimized | 12.928 s | 12.965 s | 91.5 MiB |
| FFmpeg 6.1.1 / libdav1d | 5.478 s | 5.481 s | 102.9 MiB |

The helper reduced median Mediana CPU time by 0.70%, elapsed time by 0.73% and
peak RSS by 0.37%. All 600 native 10-bit frame hashes, presentation timestamps
and durations matched the baseline and FFmpeg output in every optimized
repetition.

Raw counters are in measurements.jsonl, validation is in validation.jsonl, and
input identity and commands are in metadata.json.

## Reproduction

~~~sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj   -c Release --no-restore -p:UseSharedCompilation=false --disable-build-servers
taskset -c 0 dotnet benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison.dll   video-corpus netflix-dinner-scene-av1-main10.mp4 output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 1 -copyts   -i netflix-dinner-scene-av1-main10.mp4 -map 0:v:0 -an -c:v rawvideo   -pix_fmt yuv420p10le -fps_mode passthrough -threads 1 -f framehash   -hash sha256 reference.framehash
~~~

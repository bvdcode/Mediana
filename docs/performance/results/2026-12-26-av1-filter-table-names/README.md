# AV1 filter-block lookup tables

This comparison decodes all 600 frames of the 1280x720 AV1 Main 10 Dinner
Scene input. Width4 and Height4 previously recreated the same collection
literal inside each property access. The values are now named immutable spans
owned by the filter-block model.

Three fresh Release JIT Mediana processes were used for each build on one
logical CPU. The FFmpeg reference is the same three-process run used by the
preceding AV1 loop-filter measurement on this exact input.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 12.788 s | 12.864 s | 91.4 MiB |
| Mediana optimized | 12.900 s | 12.996 s | 91.6 MiB |
| FFmpeg 6.1.1 / libdav1d | 5.478 s | 5.481 s | 102.9 MiB |

The lookup-table refactor changed median Mediana CPU time by +0.87%, elapsed
time by +1.03% and peak RSS by +0.32% in this short series. It is retained as
a readability improvement, not as a speed claim. All 600 native 10-bit frame
hashes, presentation timestamps and durations matched the baseline and
FFmpeg output in every optimized repetition.

Raw counters are in measurements.jsonl, validation is in validation.jsonl, and
input identity and commands are in metadata.json.

## Reproduction

~~~sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj   -c Release --no-restore -p:UseSharedCompilation=false --disable-build-servers
taskset -c 0 dotnet benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison.dll   video-corpus netflix-dinner-scene-av1-main10.mp4 output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 1 -copyts   -i netflix-dinner-scene-av1-main10.mp4 -map 0:v:0 -an -c:v rawvideo   -pix_fmt yuv420p10le -fps_mode passthrough -threads 1 -f framehash   -hash sha256 reference.framehash
~~~

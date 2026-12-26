# AV1 Wiener restoration structure

This comparison decodes all 600 frames of the 1280x720 AV1 Main 10 Dinner
Scene input. Wiener restoration now receives an immutable parameter value and
a typed view over the seven vertical rows used by the filter. The scalar and
SIMD paths share the same row model and coefficient calculations.

Five fresh Release JIT Mediana processes were used for each build on one
logical CPU. The FFmpeg reference is the same exact-input reference used by
the preceding AV1 measurements.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 12.985 s | 13.018 s | 94.6 MiB |
| Mediana refactored | 12.937 s | 12.977 s | 94.8 MiB |
| FFmpeg 6.1.1 / libdav1d | 5.478 s | 5.481 s | 102.7 MiB |

The refactor preserved the output contract. Median CPU time changed by
−0.37% and elapsed time by −0.31%, while peak RSS changed by +0.14% in this
series. The difference is within normal run-to-run variation and is recorded
as a structural simplification without a claimed performance gain.

All 600 native 10-bit frame hashes, presentation timestamps and durations
matched the baseline and the FFmpeg reference in every repetition.

## Reproduction

~~~sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj -c Release --no-restore -p:UseSharedCompilation=false --disable-build-servers
taskset -c 0 dotnet benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison.dll video-corpus netflix-dinner-scene-av1-main10.mp4 output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 1 -copyts -i netflix-dinner-scene-av1-main10.mp4 -map 0:v:0 -an -c:v rawvideo -pix_fmt yuv420p10le -fps_mode passthrough -threads 1 -f framehash -hash sha256 reference.framehash
~~~

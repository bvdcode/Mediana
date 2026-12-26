# AV1 subpixel interpolation pipeline

This comparison decodes all 600 frames of the 1280x720 AV1 Main 10 Dinner
Scene input. The horizontal interpolation method now delegates scaled
positions and interior SIMD/scalar processing to focused helpers. Boundary
handling and the interpolation arithmetic are unchanged.

Five fresh Release JIT Mediana processes were used for each build on one
logical CPU. The FFmpeg reference is the same exact-input reference used by
the preceding AV1 measurements.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 13.082 s | 13.213 s | 94.7 MiB |
| Mediana refactored | 12.937 s | 13.074 s | 94.5 MiB |
| FFmpeg 6.1.1 / libdav1d | 5.478 s | 5.481 s | 102.9 MiB |

The refactor reduced median Mediana CPU time by 1.11% and elapsed time by
1.05% in this series. Peak RSS changed by -0.18%. All 600 native 10-bit frame
hashes, presentation timestamps and durations matched the baseline and the
FFmpeg reference in every repetition.

Raw counters are in `measurements.jsonl`, validation is in `validation.jsonl`,
and input identity and commands are in `metadata.json`.

## Reproduction

~~~sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj -c Release --no-restore -p:UseSharedCompilation=false --disable-build-servers
taskset -c 0 dotnet benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison.dll video-corpus netflix-dinner-scene-av1-main10.mp4 output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 1 -copyts -i netflix-dinner-scene-av1-main10.mp4 -map 0:v:0 -an -c:v rawvideo -pix_fmt yuv420p10le -fps_mode passthrough -threads 1 -f framehash -hash sha256 reference.framehash
~~~

# AV1 inverse-DCT bit-reversal tables

This comparison decodes all 600 frames of the 1280x720 AV1 Main 10 Dinner
Scene input. The inverse DCT previously recalculated the bit-reversed target
for every coefficient. The transform now selects a named immutable permutation
for each supported DCT length and swaps each pair once.

Five fresh Release JIT Mediana processes were used for each build on one
logical CPU. FFmpeg ran in three fresh one-thread processes.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 12.986 s | 13.260 s | 91.6 MiB |
| Mediana optimized | 12.910 s | 12.951 s | 91.5 MiB |
| FFmpeg 6.1.1 / libdav1d | 5.654 s | 5.676 s | 102.1 MiB |

The immutable permutations reduced median Mediana CPU time by 0.59% and
elapsed time by 2.33%. Peak RSS changed by -0.11%. All 600 native 10-bit frame
hashes, presentation timestamps and durations matched the baseline and FFmpeg
output in every optimized repetition.

Raw counters are in measurements.jsonl, validation is in validation.jsonl, and
input identity and commands are in metadata.json.

## Reproduction

~~~sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj   -c Release --no-restore -p:UseSharedCompilation=false --disable-build-servers
taskset -c 0 dotnet benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison.dll   video-corpus netflix-dinner-scene-av1-main10.mp4 output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 1 -copyts   -i netflix-dinner-scene-av1-main10.mp4 -map 0:v:0 -an -c:v rawvideo   -pix_fmt yuv420p10le -fps_mode passthrough -threads 1 -f framehash   -hash sha256 reference.framehash
~~~

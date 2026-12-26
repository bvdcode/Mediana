# VP8 decoder motion-reader tables

This comparison decodes all 1,440 frames of the 60-second 1280x720 VP8
Profile 0 WebM input. The motion reader contained three repeated collection
literals in its hot parsing paths. They are now named immutable span tables,
beside the other VP8 probability tables. The change keeps the parsing code
focused on decisions and makes the codec tables discoverable in one place.

Ten fresh Release JIT Mediana processes were used for each build on one
logical CPU. FFmpeg ran in three fresh one-thread processes.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 4.381 s | 4.477 s | 66.7 MiB |
| Mediana optimized | 4.404 s | 4.541 s | 68.0 MiB |
| FFmpeg 6.1.1 VP8 decoder | 5.999 s | 6.019 s | 67.0 MiB |

The refactor changed the median CPU time by +0.52%, elapsed time by +1.44% and
peak RSS by +1.92% in this noisy local series. It should be treated as a
readability and maintainability improvement, not as a speed optimization.
All 1,440 frame hashes matched the baseline and FFmpeg output after timestamp
normalization in every optimized repetition.

Raw counters are in measurements.jsonl, validation is in validation.jsonl,
and input identity and commands are in metadata.json.

## Reproduction

~~~sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj   -c Release --no-restore -p:UseSharedCompilation=false --disable-build-servers
taskset -c 0 dotnet benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison.dll   video-corpus vp8-720p-60s.webm output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 1 -copyts -noautorotate   -i vp8-720p-60s.webm -map 0:0 -an -sn -dn -c:v rawvideo   -pix_fmt yuv420p -fps_mode passthrough -threads 1 -f framehash   -hash sha256 reference.framehash
~~~

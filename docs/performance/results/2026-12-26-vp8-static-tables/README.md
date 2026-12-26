# VP8 decoder static probability tables

This comparison decodes all 1,440 frames of the 60-second 1280x720 VP8
Profile 0 WebM input. The VP8 decoder previously created the inter-frame luma
tree and split-block probability spans inside the macroblock loops. Those
immutable tables now have named static spans beside the other decoder tables.

The five-process Mediana baseline and optimized series use the same Release JIT
operation consumer and one logical CPU. FFmpeg was run in three fresh
processes with one thread. Native AOT is not part of this series because the
publish step did not produce an executable in the measurement environment.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 4.505 s | 4.595 s | 67.3 MiB |
| Mediana optimized | 4.415 s | 4.425 s | 67.0 MiB |
| FFmpeg 6.1.1 VP8 decoder | 6.119 s | 6.119 s | 67.3 MiB |

Against the previous Mediana build, the static tables reduced median CPU time
by 2.00%, elapsed time by 3.71% and peak RSS by 0.38%. All 1,440 frame hashes
matched the baseline and FFmpeg output after timestamp normalization in every
optimized repetition. The decoder output remains byte-identical.

Raw per-process counters are in `measurements.jsonl`, validation is in
`validation.jsonl`, and input and command identity are in `metadata.json`.

## Reproduction

```sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release --no-restore -p:UseSharedCompilation=false --disable-build-servers
taskset -c 0 dotnet benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison.dll \
  video-corpus vp8-720p-60s.webm output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 1 -copyts -noautorotate \
  -i vp8-720p-60s.webm -map 0:0 -an -sn -dn -c:v rawvideo \
  -pix_fmt yuv420p -fps_mode passthrough -threads 1 -f framehash \
  -hash sha256 reference.framehash
```

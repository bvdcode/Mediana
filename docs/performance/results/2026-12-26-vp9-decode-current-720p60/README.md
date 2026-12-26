# VP9 decoding on the current 720p corpus

This comparison decodes all 1,440 frames of the 60-second 1280x720 VP9
Profile 0 WebM input. Both engines write a SHA-256 framehash stream. The
candidate reuses the inverse-transform workspace and uses direct byte samples
for the 8-bit loop filter. High-bit-depth streams keep the generic path.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 13.630 s | 13.603 s | 36.6 MiB |
| Mediana optimized | 13.317 s | 13.320 s | 37.6 MiB |
| FFmpeg 6.1.1 VP9 decoder | 9.126 s | 5.680 s | 70.0 MiB |

Relative to the Mediana baseline, the optimized build reduced median CPU time
by 2.30% and elapsed time by 2.08%. Peak RSS increased by 1 MiB, or 2.73%,
which is the measured cost of the faster path. The FFmpeg row is the reference
pass collected with the optimized build. Mediana used 46.2% less peak RSS and
took 1.46 times as much CPU time and 2.35 times as much elapsed time on that
pass.

All 1,440 frame hashes, dimensions and frame timings matched. Rational clocks
were compared exactly with a one-microsecond quantization tolerance. The
validation record reports zero differing hashes and zero differing timings.
This confirms a reproducible decoder improvement while VP9 remains a CPU
optimization target on this corpus.

Raw optimized counters are in `measurements.jsonl`, baseline counters are in
`baseline-measurements.jsonl`, frame-level validation is in `validation.jsonl`,
and input and command metadata are in `metadata.json`.

## Reproduction

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \\
  -c Release -r linux-x64 -o artifacts/comparison/operations -p:PublishAot=true
Mediana.OperationComparison video-corpus vp9-720p-60s.webm output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 2 -copyts -noautorotate \\
  -i vp9-720p-60s.webm -map 0:0 -an -sn -dn -c:v rawvideo \\
  -pix_fmt yuv420p -fps_mode passthrough -threads 1 -f framehash \\
  -hash sha256 reference.framehash
```

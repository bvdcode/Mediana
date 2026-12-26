# VP9 DCT permutation optimization

This comparison decodes all 1,440 frames of the 60-second 1280x720 VP9
Profile 0 WebM input. The decoder previously copied every DCT block into a
scratch span before applying a fixed bit-reversal permutation. The permutation
is self-inverse, so DCT blocks now exchange each pair in place. ADST keeps the
scratch span because its ordering still requires a copied input.

The baseline is the earlier VP9 optimization build from the same corpus. It
already included transform workspace reuse and the specialized 8-bit loop
filter. The optimized run used three fresh processes. The baseline file
contains five fresh processes from the preceding comparison.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 13.317 s | 13.320 s | 37.6 MiB |
| Mediana optimized | 12.816 s | 12.743 s | 36.5 MiB |
| FFmpeg 6.1.1 VP9 decoder | 8.639 s | 8.667 s | 70.1 MiB |

Against the previous Mediana build, the DCT permutation reduced median CPU time
by 3.76%, elapsed time by 4.33% and peak RSS by 2.99%. The FFmpeg pass used the
same two-CPU affinity and produced the reference framehash stream.

All 1,440 frame hashes and frame timings matched in every optimized repetition.
The output payload is unchanged at 162,188 bytes. This optimization improves a
real 720p decode path while retaining the existing high-bit-depth and ADST
behavior.

Raw optimized counters are in `measurements.jsonl`, baseline counters are in
`baseline-measurements.jsonl`, validation is in `validation.jsonl`, and input
and command identity are in `metadata.json`.

## Reproduction

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release -r linux-x64 -o artifacts/comparison/operations -p:PublishAot=true
Mediana.OperationComparison video-corpus vp9-720p-60s.webm output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 2 -copyts -noautorotate \
  -i vp9-720p-60s.webm -map 0:0 -an -sn -dn -c:v rawvideo \
  -pix_fmt yuv420p -fps_mode passthrough -threads 1 -f framehash \
  -hash sha256 reference.framehash
```

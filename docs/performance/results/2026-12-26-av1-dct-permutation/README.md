# AV1 inverse-DCT permutation optimization

This before-and-after comparison decodes all 600 frames of the Xiph Netflix
Dinner Scene Main 10 MP4. Both Mediana builds and the FFmpeg reference write
complete frame-hash streams. Five fresh-process repetitions ran on one logical
CPU with warm filesystem cache.

The optimized transform replaces the old temporary `stackalloc` copy used for
bit-reversal with symmetric in-place swaps. The permutation is an involution,
so every pair is exchanged once and no coefficient is lost. This removes one
full coefficient-buffer copy from every non-4-point DCT invocation.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 9.956 s | 10.606 s | 55.6 MiB |
| Mediana optimized | 9.869 s | 10.075 s | 55.7 MiB |
| FFmpeg 6.1.1 / libdav1d | 5.798 s | 5.919 s | 102.1 MiB |

The optimized build reduced median Mediana CPU time by 0.88% and elapsed time
by 5.01% on this five-repeat series. Peak RSS increased by 131,072 bytes,
0.22%. The reference row is the FFmpeg pass from the optimized run.

All 600 native 10-bit frame hashes, presentation timestamps and durations
matched in every baseline and optimized repetition. The validation files report
zero differing frame hashes and zero differing timings.

Raw optimized counters are in `measurements.jsonl`, baseline counters are in
`baseline-measurements.jsonl`, frame-level validation is in `validation.jsonl`,
and the input and command metadata are in `metadata.json`.

## Reproduction

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \\
  -c Release -r linux-x64 -o artifacts/comparison/operations -p:PublishAot=true
Mediana.OperationComparison video-corpus dinner-scene.mp4 output.framehash 0
ffmpeg -nostdin -v error -xerror -threads 1 -copyts -i dinner-scene.mp4 \\
  -map 0:v:0 -an -c:v rawvideo -pix_fmt yuv420p10le -fps_mode passthrough \\
  -threads 1 -f framehash -hash sha256 reference.framehash
```

# FLAC decoding on a complete real stereo track

This comparison decodes a complete real 596.48-second 48 kHz stereo FLAC track to interleaved signed 32-bit PCM. Both engines produce 28,631,040 samples per channel and 229,048,320 output bytes.

| Engine | CPU | Elapsed | Peak RSS | PCM bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 0.727 s | 0.771 s | 53.2 MiB | 229,048,320 |
| Mediana | 1.087 s | 1.402 s | 18.6 MiB | 229,048,320 |

The decoded PCM is byte-identical. Mediana is 65.0% lower peak RSS, while using 49.6% more CPU time and 81.8% more elapsed time than FFmpeg on this fixture.

The raw per-process counters and output hashes are in [measurements.jsonl](measurements.jsonl). The numerical comparison is in [validation.jsonl](validation.jsonl), and the input and method metadata are in [metadata.json](metadata.json).

## Reproduction

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release -r linux-x64 --self-contained true --no-restore -p:UseSharedCompilation=false \
  -o artifacts/comparison/operations
Mediana.OperationComparison audio-corpus-s32 soundtrack.flac decoded.s32 0
ffmpeg -nostdin -v error -xerror -threads 1 -i soundtrack.flac \
  -map 0:a:0 -acodec pcm_s32le -f s32le reference.s32
```

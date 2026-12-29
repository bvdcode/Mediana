# E-AC-3 decoding on a real-derived six-channel track

This comparison decodes a 60-second 48 kHz six-channel E-AC-3 raw stream to interleaved Float32 PCM. Both engines produce 2,880,000 samples per channel and 69,120,000 output bytes.

| Engine | CPU | Elapsed | Peak RSS | PCM bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 0.159 s | 0.186 s | 52.9 MiB | 69,120,000 |
| Mediana managed Release | 1.595 s | 2.134 s | 42.6 MiB | 69,120,000 |

The decoders produce the same sample count. Mediana's coded channel order is aligned to FFmpeg's standard 5.1(side) order by explicit channel labels before comparison. The aligned samples have 38.64 dB sample SNR, 0.0188663602 maximum absolute difference and 0.0002186496 RMSE. Mediana is 19.4% lower peak RSS, while using 904.8% more CPU time and 1045.8% more elapsed time on this fixture. The Mediana measurement uses the managed .NET 11 Release consumer, so it is a decoder and managed-runtime comparison rather than a Native AOT comparison.

The raw per-process counters and output hashes are in [measurements.jsonl](measurements.jsonl). The numerical comparison is in [validation.jsonl](validation.jsonl), and the input and method metadata are in [metadata.json](metadata.json).

## Reproduction

```sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release --no-restore -m:1 -nr:false -p:UseSharedCompilation=false
DOTNET_ROOT=/home/kasm-user/.local/opt/dotnet \
  benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison \
  audio-corpus eac3-real60.eac3 decoded.f32 0
ffmpeg -nostdin -v error -xerror -threads 1 -i eac3-real60.eac3 \
  -map 0:a:0 -acodec pcm_f32le -f f32le reference.f32
```

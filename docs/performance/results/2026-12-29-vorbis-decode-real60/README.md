# Vorbis decoding on a real stereo track

This comparison decodes a 60-second real 48 kHz stereo Vorbis Ogg track to interleaved Float32 PCM. Both engines produce 2,880,000 samples per channel and 23,040,000 output bytes.

| Engine | CPU | Elapsed | Peak RSS | PCM bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 0.120 s | 0.149 s | 53.1 MiB | 23,040,000 |
| Mediana managed Release | 0.724 s | 0.782 s | 42.1 MiB | 23,040,000 |

The decoders produce the same sample count. Their floating-point samples are not byte-identical. Against the FFmpeg output, Mediana has 136.49 dB sample SNR, 0.0000000894 maximum absolute difference and 0.000000002085 RMSE. Mediana is 20.7% lower peak RSS, while using 504.5% more CPU time and 423.5% more elapsed time on this fixture. The Mediana measurement uses the managed .NET 11 Release consumer, so it is a decoder and managed-runtime comparison rather than a Native AOT comparison.

The raw per-process counters and output hashes are in [measurements.jsonl](measurements.jsonl). The numerical comparison is in [validation.jsonl](validation.jsonl), and the input and method metadata are in [metadata.json](metadata.json).

## Reproduction

```sh
dotnet build benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release --no-restore -m:1 -nr:false -p:UseSharedCompilation=false
DOTNET_ROOT=/home/kasm-user/.local/opt/dotnet \
  benchmarks/Mediana.MediaComparison/Operations/bin/Release/net11.0/Mediana.OperationComparison \
  audio-corpus vorbis-real60.ogg decoded.f32 0
ffmpeg -nostdin -v error -xerror -threads 1 -i vorbis-real60.ogg \
  -map 0:a:0 -acodec pcm_f32le -f f32le reference.f32
```

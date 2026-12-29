# Opus decoding on a real stereo audio track

This comparison decodes the first 60 seconds of a real 48 kHz stereo Opus Ogg track to interleaved Float32 PCM. Both engines produce 2,880,648 samples per channel and 23,045,184 output bytes.

| Engine | CPU | Elapsed | Peak RSS | PCM bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1/libopus | 0.154 s | 0.185 s | 53.0 MiB | 23,045,184 |
| Mediana | 0.139 s | 0.166 s | 16.2 MiB | 23,045,184 |

The decoders produce the same sample count. Their floating-point samples are not byte-identical, which is expected for independent Opus implementations. Against the FFmpeg output, Mediana has 48.09 dB sample SNR, 0.01014 maximum absolute difference and 0.00005543 RMSE. Mediana is 69.3% lower peak RSS, 9.6% lower CPU time and 10.3% lower elapsed time on this fixture.

The raw per-process counters and output hashes are in [measurements.jsonl](measurements.jsonl). The numerical comparison is in [validation.jsonl](validation.jsonl), and the input and method metadata are in [metadata.json](metadata.json).

## Reproduction

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release -r linux-x64 --self-contained true --no-restore -p:UseSharedCompilation=false \
  -o artifacts/comparison/operations
Mediana.OperationComparison audio-corpus opus-real60.ogg decoded.f32 0
ffmpeg -nostdin -v error -xerror -threads 1 -i opus-real60.ogg \
  -map 0:a:0 -acodec pcm_f32le -f f32le reference.f32
```

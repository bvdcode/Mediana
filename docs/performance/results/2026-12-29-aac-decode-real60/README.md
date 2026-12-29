# AAC decoding on a real six-channel audio track

This comparison decodes the first 60 seconds of a real 48 kHz six-channel AAC-LC M4A track to interleaved Float32 PCM. Both engines produce 2,880,512 samples per channel and 69,132,288 output bytes.

| Engine | CPU | Elapsed | Peak RSS | PCM bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1 native AAC | 0.156 s | 0.186 s | 55.7 MiB | 69,132,288 |
| Mediana | 0.133 s | 0.162 s | 19.5 MiB | 69,132,288 |

The decoders produce the same sample count. Their floating-point samples are not byte-identical, which is expected for independent AAC implementations. Against the FFmpeg output, Mediana has 33.54 dB sample SNR, 0.09800 maximum absolute difference and 0.0003934 RMSE. Mediana is 65.0% lower peak RSS, 15.1% lower CPU time and 13.3% lower elapsed time on this fixture.

The raw per-process counters and output hashes are in [measurements.jsonl](measurements.jsonl). The numerical comparison is in [validation.jsonl](validation.jsonl), and the input and method metadata are in [metadata.json](metadata.json).

## Reproduction

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release -r linux-x64 --self-contained true --no-restore -p:UseSharedCompilation=false \
  -o artifacts/comparison/operations
Mediana.OperationComparison audio-corpus aac-real60.m4a decoded.f32 0
ffmpeg -nostdin -v error -xerror -threads 1 -i aac-real60.m4a \
  -map 0:a:0 -acodec pcm_f32le -f f32le reference.f32
```

# MP3 decoding on a real stereo track

This comparison decodes a 60.024-second real 48 kHz stereo MP3 track to interleaved Float32 PCM. Mediana emits 2,881,152 samples per channel. FFmpeg trims the 1,105-sample MP3 decoder-delay prefix and emits 2,880,047 samples per channel.

| Engine | CPU | Elapsed | Peak RSS | PCM bytes |
| --- | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 0.110 s | 0.138 s | 53.2 MiB | 23,040,376 |
| Mediana | 0.132 s | 0.159 s | 19.0 MiB | 23,049,216 |

After removing the 1,105 leading Mediana samples, the aligned outputs have 123.27 dB sample SNR, 0.0000004172 maximum absolute difference and 0.000000009147 RMSE. The output hashes and byte lengths differ only because of the retained decoder-delay prefix. Mediana is 64.3% lower peak RSS, 19.8% higher CPU time and 15.2% higher elapsed time. Outputs align after the retained 1,105-sample decoder delay.

The raw per-process counters and output hashes are in [measurements.jsonl](measurements.jsonl). The numerical comparison is in [validation.jsonl](validation.jsonl), and the input and method metadata are in [metadata.json](metadata.json).

## Reproduction

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release -r linux-x64 --self-contained true --no-restore -p:UseSharedCompilation=false \
  -o artifacts/comparison/operations
Mediana.OperationComparison audio-corpus mp3-real60.mp3 decoded.f32 0
ffmpeg -nostdin -v error -xerror -threads 1 -i mp3-real60.mp3 \
  -map 0:a:0 -acodec pcm_f32le -f f32le reference.f32
```

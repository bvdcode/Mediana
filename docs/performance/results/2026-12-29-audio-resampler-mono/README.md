# Mono audio resampler contiguous history

This comparison measures a bounded-history optimization in the mono downmix and 48-to-16 kHz resampling pipeline on the complete `long-session.mp3` input. The optimized path duplicates the ring contents and uses a contiguous span for mono convolution. On AVX-capable CPUs the dot product uses four-wide double-precision vectors, while the scalar contiguous loop remains the fallback. The multi-channel path keeps the existing traversal.

Five fresh Release JIT CLI processes were used for each Mediana build and five fresh FFmpeg 6.1.1 processes. Every process was pinned to logical CPUs 0 and 6.

| Build | CPU | Elapsed | Peak RSS | Output bytes |
| --- | ---: | ---: | ---: | ---: |
| Mediana baseline | 11.553 s | 10.515 s | 100.1 MiB | 78,723,840 |
| Mediana optimized | 8.590 s | 7.720 s | 100.1 MiB | 78,723,840 |
| FFmpeg / libswresample | 3.386 s | 3.019 s | 100.3 MiB | 78,723,072 |

The contiguous mono history and AVX dot product reduced Mediana median CPU time by 25.65% and elapsed time by 26.57%. Median peak RSS changed by 0.01%. Baseline and optimized Mediana outputs are byte-identical with SHA-256 `ac9b640c9b01dc128a268b7846e84ea1d9afb6bafc124a6393034c29b8e4ee65`.

FFmpeg completed successfully with 39,361,536 samples. Mediana produced 39,361,920 samples under its existing exact-output-length contract, so the two implementations are not byte-identical. Over the common 39,361,536 samples, 39,085,218 differ, with RMSE 1,203.720 and maximum absolute error 27,968. The optimization leaves Mediana output unchanged.

Raw counters are in [measurements.jsonl](measurements.jsonl), validation is in [validation.jsonl](validation.jsonl), and input identity is in [metadata.json](metadata.json).

## Reproduction

```sh
dotnet build tools/Mediana.Cli/Mediana.Cli.csproj -c Release --no-restore -p:UseSharedCompilation=false --disable-build-servers
taskset -c 0,6 dotnet tools/Mediana.Cli/bin/Release/net11.0/Mediana.Cli.dll audio resample long-session.mp3 output.pcm --sample-rate 16000 --gains 0.5 0.5 --no-color
ffmpeg -nostdin -v error -xerror -threads 2 -i long-session.mp3 -af 'pan=mono|c0=0.5*c0+0.5*c1,aresample=16000' -c:a pcm_s16le -threads 2 -f s16le ffmpeg.pcm
```

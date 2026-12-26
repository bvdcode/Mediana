# Audio Float64 to PCM16 conversion

This comparison processes the complete 2,460.096-second stereo MP3 through the
mono downmix and 48-to-16 kHz resampling pipeline. The PCM16 conversion now
shares one finite floating-point scalar routine for Float32 tails and Float64
input, and interleaved Float64 frames use a direct conversion path.

Five fresh Release JIT CLI processes were used for each Mediana build on two
pinned logical CPUs.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana without Float64 direct path | 12.148 s | 11.845 s | 59.3 MiB |
| Mediana with Float64 direct path | 11.402 s | 10.355 s | 59.4 MiB |
| FFmpeg / libswresample | 3.333 s | 3.376 s | 90.8 MiB |

The direct path reduced Mediana median CPU time by 6.14% and elapsed time by
12.58%. Peak RSS increased by 0.25%. All five Mediana outputs are byte-identical
with hash `b7b31a4e4f3a84418a67b1f3f6f1ff831b45853d505643f126e18e61af7b1e39`.

Compared with FFmpeg, the output has 16,624,693 differing samples, RMSE 5.465
and maximum absolute error 609, matching the established resampling record.

Raw counters are in `measurements.jsonl`, validation is in `validation.json`,
and input identity is in `metadata.json`.

## Reproduction

~~~sh
dotnet build tools/Mediana.Cli/Mediana.Cli.csproj -c Release --no-restore -p:UseSharedCompilation=false --disable-build-servers
dotnet tools/Mediana.Cli/bin/Release/net11.0/Mediana.Cli.dll audio resample long-session.mp3 output.pcm --sample-rate 16000 --gains 0.5 0.5 --no-color
ffmpeg -nostdin -v error -xerror -threads 2 -i long-session.mp3 -af 'pan=mono|c0=0.5*c0+0.5*c1,aresample=16000' -c:a pcm_s16le -threads 2 -f s16le ffmpeg.pcm
~~~

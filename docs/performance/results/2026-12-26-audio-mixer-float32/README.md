# Audio channel mixer Float32 path

This comparison processes the complete 2,460.096-second stereo MP3 through the
same mono downmix and 48-to-16 kHz resampling pipeline. The audio channel mixer
now has a direct interleaved Float32-to-Float64 path for its common input and
output representations. Other formats continue through the general matrix
implementation.

Five fresh Release JIT CLI processes were used for each mixer build. The
resampler already includes its ring-indexed interior path. FFmpeg uses the same
input and downmix filter.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana before mixer path | 21.199 s | 13.506 s | 90.7 MiB |
| Mediana with Float32 mixer path | 17.019 s | 11.364 s | 90.8 MiB |
| FFmpeg / libswresample | 3.333 s | 3.376 s | 90.8 MiB |

The mixer change reduced median Mediana CPU time by 19.72% and elapsed time by
15.86%. Peak RSS changed by +0.09%. All five Mediana outputs have the same PCM
hash `b7b31a4e4f3a84418a67b1f3f6f1ff831b45853d505643f126e18e61af7b1e39`.

The comparison with FFmpeg has 16,624,693 differing samples, RMSE 5.465 and
maximum absolute error 609, matching the existing resampling quality record.

Raw counters are in `measurements.jsonl`, validation is in `validation.jsonl`,
and input identity and commands are in `metadata.json`.

## Reproduction

~~~sh
dotnet build tools/Mediana.Cli/Mediana.Cli.csproj -c Release --no-restore -p:UseSharedCompilation=false --disable-build-servers
dotnet tools/Mediana.Cli/bin/Release/net11.0/Mediana.Cli.dll audio resample long-session.mp3 output.pcm --sample-rate 16000 --gains 0.5 0.5 --no-color
ffmpeg -nostdin -v error -xerror -threads 2 -i long-session.mp3 -af 'pan=mono|c0=0.5*c0+0.5*c1,aresample=16000' -c:a pcm_s16le -threads 2 -f s16le ffmpeg.pcm
~~~

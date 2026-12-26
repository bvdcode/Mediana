# Audio resampler steady-state pipeline

This comparison processes the complete 2,460.096-second stereo MP3 from 48 kHz
to mono PCM16LE at 16 kHz. The resampler uses a ring-indexed interior
convolution path and copies interleaved Float32 input blocks directly into its
history ring. Other layouts and sample formats continue through the general
copy path.

Five fresh Release JIT CLI processes were used for each Mediana build and for
FFmpeg. The same input, downmix coefficients and output format were used in
every process.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 29.659 s | 21.604 s | 91.3 MiB |
| Mediana optimized | 21.938 s | 13.185 s | 90.6 MiB |
| FFmpeg / libswresample | 3.333 s | 3.376 s | 90.8 MiB |

Relative to the original implementation, the combined change reduced median
Mediana CPU time by 26.03% and elapsed time by 38.97%. Peak RSS changed by
-0.58%. All five Mediana outputs have the same PCM hash
`b7b31a4e4f3a84418a67b1f3f6f1ff831b45853d505643f126e18e61af7b1e39`.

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

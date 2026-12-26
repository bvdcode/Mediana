# Audio resampler interior window

This comparison processes the complete 2,460.096-second stereo MP3 from 48 kHz
to mono PCM16LE at 16 kHz. `AudioResampler` now uses a dedicated interior
convolution path when the whole filter window is present in the bounded ring.
The existing boundary-extension path remains responsible for the beginning and
end of the stream.

Five fresh Release JIT CLI processes were used for each Mediana build and for
FFmpeg. The same input, downmix coefficients and output format were used in
every process.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Mediana baseline | 29.796 s | 22.660 s | 91.1 MiB |
| Mediana optimized | 21.872 s | 15.892 s | 90.7 MiB |
| FFmpeg / libswresample | 3.333 s | 3.376 s | 90.8 MiB |

The interior path reduced median Mediana CPU time by 26.59% and elapsed time by
29.87%. Peak RSS changed by -0.38%. All five Mediana outputs have the original
PCM hash `b7b31a4e4f3a84418a67b1f3f6f1ff831b45853d505643f126e18e61af7b1e39`.

The output remains numerically equivalent to the previous Mediana result. The
comparison with FFmpeg has 16,624,693 differing samples, RMSE 5.465 and maximum
absolute error 609, matching the existing resampling quality record.

Raw counters are in `measurements.jsonl`, validation is in `validation.jsonl`,
and input identity and commands are in `metadata.json`.

## Reproduction

~~~sh
dotnet build tools/Mediana.Cli/Mediana.Cli.csproj -c Release --no-restore -p:UseSharedCompilation=false --disable-build-servers
dotnet tools/Mediana.Cli/bin/Release/net11.0/Mediana.Cli.dll audio resample long-session.mp3 output.pcm --sample-rate 16000 --gains 0.5 0.5 --no-color
ffmpeg -nostdin -v error -xerror -threads 2 -i long-session.mp3 -af 'pan=mono|c0=0.5*c0+0.5*c1,aresample=16000' -c:a pcm_s16le -threads 2 -f s16le ffmpeg.pcm
~~~

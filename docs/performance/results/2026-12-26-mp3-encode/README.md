# MP3 Layer III encoding

This row adds a complete MP3 encoding comparison to the format matrix. The
input is the repository's 5.73-second 48 kHz stereo PCM16 music WAVE. The
comparison consumer converts decoded PCM to the Float32 interleaved format
required by the managed encoder. Mediana and FFmpeg 6.1.1/libmp3lame encode at
128 kbit/s with one worker. Both outputs are decoded to Float32 PCM outside the
timed operation and compared with the source. The Mediana iTunSMPB priming and
padding are removed before comparison.

| Engine | CPU | Elapsed | Peak RSS | MP3 bytes | Source SNR | Source RMSE |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| FFmpeg 6.1.1/libmp3lame | 83.2 ms | 84.3 ms | 54.1 MiB | 92,589 | 26.01 dB | 0.00930 |
| Mediana | 73.7 ms | 76.3 ms | 32.3 MiB | 92,800 | 66.12 dB | 0.000092 |

Medians cover three fresh processes pinned to logical CPU 0. Mediana used 40.3%
less peak RSS, 11.6% less CPU time and 9.5% less elapsed time on this fixture.
Its output was 0.23% larger. The quality result is specific to this music
fixture and these encoder settings. Longer speech and music inputs are still
needed before drawing codec-quality conclusions.

All three pairs decoded to the source frame count after trimming. The full
per-process counters and output hashes are in `measurements.json`. The decoded
quality records are in `validation.jsonl`.

## Reproduction

Build the Native AOT comparison consumer and invoke the new operation with the
same source and bitrate:

```sh
dotnet publish benchmarks/Mediana.MediaComparison/Operations/Mediana.OperationComparison.csproj \
  -c Release -r linux-x64 -o artifacts/comparison/operations -p:PublishAot=true
Mediana.OperationComparison mp3-encode music.wav mediana.mp3 128000
ffmpeg -nostdin -v error -xerror -threads 1 -i music.wav -map 0:a:0 -vn \
  -c:a libmp3lame -b:a 128k -threads 1 reference.mp3
```

Use `benchmarks/Mediana.MediaComparison/run_comparison.py` for fresh alternating
repetitions when GNU `time` is available. The source hash, revision and exact
scope are recorded in `metadata.json`.

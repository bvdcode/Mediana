# FATE ALAC decode and encode reference

[FATE inside.m4a](https://fate-suite.ffmpeg.org/lossless-audio/inside.m4a) contains
stereo 44.1 kHz, 16-bit ALAC, about 11.89 seconds. The compressed input is
1,375,593 bytes and its SHA-256 is `882dd6d3636175459564df1be2c17719bf0df3d5842ff3a03c59f8a32774bf0b`.

## Decode

Mediana `f9423ff4` ran in .NET 11 Native AOT for Linux x64.
Five alternating fresh-process pairs with FFmpeg 6.1.1 used logical CPUs 2 and 4
on an Intel Core i5-12450H. Each operation demuxed the complete input, decoded
native interleaved signed 32-bit PCM and hashed it before writing a digest.
FFmpeg used two decoder threads.

| Decoder | Median CPU / elapsed / peak RSS |
| --- | ---: |
| FFmpeg | 75 ms / 68 ms / 55.7 MB |
| Mediana | 59 ms / 57 ms / 17.6 MB |

Both produced the same SHA-256 of the native PCM. The decoded stream contains
524,277 samples per channel and 4,194,216 bytes.

```sh
Mediana.OperationComparison audio inside.m4a mediana.audiohash
ffmpeg -nostdin -v error -xerror -threads 2 -i inside.m4a -map 0:a:0 \
  -vn -sn -dn -c:a pcm_s32le -f hash -hash sha256 reference.audiohash
```

[Measurements](measurements.jsonl) · [Sample verification](validation.jsonl) ·
[Run metadata](metadata.json)

## Encode reference

Use the same original samples as PCM16 WAVE. The WAVE SHA-256 is
`38d3126093a93e882e22c32e7212909452eeb93157a9c69d8646e6ec6cd461e0`.

```sh
ffmpeg -nostdin -v error -xerror -threads 2 -i inside.m4a -map 0:a:0 \
  -vn -sn -dn -map_metadata -1 -c:a pcm_s16le inside-pcm16.wav
ffmpeg -nostdin -v error -xerror -threads 2 -i inside-pcm16.wav -map 0:a:0 \
  -map_metadata -1 -c:a alac -threads 2 inside-encoded.m4a
```

On the same cores, five FFmpeg reference runs used a median 80 ms / 400 ms / 55.7 MB
in CPU time, elapsed time and peak RSS. The encoded files were byte-identical,
at 1,271,741 bytes, and decoded to the same PCM SHA-256 as
the original FATE input. [Paired Mediana encoding measurements on FATE and FFmpeg Samples](../2026-12-10-alac-encode/README.md)

[Encoder reference runs](encode-reference.jsonl) · [Audio comparisons](../../audio.md)

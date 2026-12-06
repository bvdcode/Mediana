# ProRes buffered coefficient reads

The [ProRes corpus profile](../2026-12-06-prores-corpus/README.md#decoder-profile)
found frequent single-bit coefficient reads. The decoder now keeps a 64-bit
window, refills it a word at a time and counts leading zeros to read the prefix
of each variable-length code.

## Before and after

Mediana `af0ddd05` and `ba2ee0bb` are Linux x64 .NET 11 Native AOT builds.
Five alternating fresh process pairs share logical CPUs 2 and 4 of an
Intel Core i5-12450H. Both builds decode each input to EOF and hash
the native planes. The seven streams yield 192 frames per pass, all with
matching hashes, timestamps and durations.
The [ProRes FATE corpus](https://fate-suite.ffmpeg.org/prores/) covers
progressive alpha, field-coded color, and omitted grayscale chroma.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| FATE ProRes Proxy 1080i | 41.1 ms / 41.4 ms / 26.6 MB | 40.3 ms / 41.8 ms / 26.3 MB |
| FATE ProRes LT 1080i | 42.9 ms / 42.6 ms / 26.6 MB | 42.0 ms / 41.7 ms / 26.5 MB |
| FATE ProRes Standard 1080i | 41.8 ms / 42.4 ms / 26.5 MB | 40.4 ms / 40.0 ms / 26.5 MB |
| FATE ProRes HQ 1080i | 42.6 ms / 42.5 ms / 26.5 MB | 40.1 ms / 40.2 ms / 26.5 MB |
| FATE grayscale 576i | 21.8 ms / 21.7 ms / 20.1 MB | 18.4 ms / 18.9 ms / 20.1 MB |
| FATE ProRes 4444 with alpha | 63.3 ms / 63.7 ms / 34.9 MB | 61.0 ms / 61.8 ms / 35.1 MB |
| Xiph Aerial 720p30 | 6,134.5 ms / 6,125.1 ms / 31.6 MB | 4,884.8 ms / 4,877.9 ms / 31.6 MB |

Aerial CPU time and elapsed time both fall by 20.4%.

[Process measurements](before-after-measurements.jsonl) ·
[Frame verification](before-after-validation.jsonl) ·
[Input hashes and commands](before-after-metadata.json)

## Aerial against FFmpeg

Five additional pairs use FFmpeg 6.1.1 with two decoder threads and one
output thread. All 180 frames have the same hashes for each decoder as in
the [original Aerial comparison](../2026-12-06-prores-corpus/README.md).
The native ten-bit sample difference remains at most one code value.

| Implementation | Median CPU / elapsed / peak RSS |
| --- | ---: |
| FFmpeg | 3,087.6 ms / 2,051.2 ms / 107.8 MB |
| Mediana | 4,889.4 ms / 4,888.8 ms / 31.9 MB |

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Ranges](ranges.csv) · [Input hashes and commands](metadata.json)

## Decoder profile

In a separate debugger run on the same input, bit reader leaves account for
220 of 893 decoder observations, down from 408 of 1,048 in the baseline.
The inverse transform and its dot products account for 508 of 893 observations.
[Profile counts](profile.json)

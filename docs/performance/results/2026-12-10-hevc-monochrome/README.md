# HEVC monochrome decoding

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Earlier Range Extensions coverage](../2026-12-10-hevc-depth/README.md)

Mediana `ceaca641` publishes one native luma plane at eight, ten or twelve bits.
The native frame retains its conformance crop, timestamps, duration and color
labels. Monochrome frames carry no chroma location. The shared sRGB preview
converter applies the luma range and transfer directly to the selected samples.
[ITU-T H.265 §6.2 and Annex E](https://www.itu.int/rec/T-REC-H.265)

## Input preparation

The two Sony inputs are the complete bitstreams from the ITU
[Range Extensions conformance archives](https://www.itu.int/wftp3/av-arch/jctvc-site/bitstream_exchange/draft_conformance/RExt/).
They use eight and twelve bits. The [synthetic MP4 fixture](../../../../tests/Mediana.Codecs.Hevc.Tests/Data/rext-gray10.mp4),
used as `mono10.mp4`, contains 24 ten-bit pictures with conformance cropping
and B-picture reordering.

The sustained twelve-bit MP4 uses the first 300 pictures of
[Xiph Old Town Cross 720p50](https://media.xiph.org/video/derf/y4m/old_town_cross_420_720p50.y4m).
The source Y4M SHA-256 is
`0fbc2ec0c552ad693528b2e49409c7449880b9230055a7696346473d1aaf4123`.
FFmpeg 6.1.1 with libx265 3.5 prepares the input.

```sh
ffmpeg -nostdin -v error -xerror -filter_threads 1 -threads 1 \
  -i old_town_cross_420_720p50.y4m -frames:v 300 -vf setsar=1 \
  -an -pix_fmt gray12le -c:v libx265 -preset veryfast -crf 24 \
  -color_range pc -color_primaries bt709 -color_trc bt709 -colorspace bt709 \
  -x265-params 'pools=none:frame-threads=1:wpp=0:keyint=60:min-keyint=60:scenecut=0:bframes=3:repeat-headers=0:log-level=error' \
  -tag:v hvc1 -movflags +faststart old-town-cross-mono12.mp4
```

## Paired complete decode

Three alternating fresh-process pairs use .NET 11 Linux x64 Native AOT and
FFmpeg 6.1.1 on logical CPUs 2 and 4 of an Intel Core i5-12450H. FFmpeg uses
two decoder threads, one rawvideo thread and unaligned conformance cropping.
Both decoders read to EOF and emit native SHA-256 picture checksums in display
order. MP4 adds presentation timestamps and durations to comparison. Raw
Annex B has no container timing.

| Input | Encoded bytes | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| `GENERAL_8b_400_RExt_Sony_1.hevc` | 10,349 | 1 | 0.047 s / 0.047 s / 76.7 MB | 0.014 s / 0.014 s / 19.1 MB |
| `GENERAL_12b_400_RExt_Sony_1.hevc` | 38,232 | 1 | 0.051 s / 0.055 s / 71.8 MB | 0.018 s / 0.018 s / 19.4 MB |
| `mono10.mp4` | 14,148 | 24 | 0.042 s / 0.042 s / 66.3 MB | 0.015 s / 0.014 s / 19.1 MB |
| `old-town-cross-mono12.mp4` | 1,676,395 | 300 | 2.598 s / 1.703 s / 100.4 MB | 2.588 s / 2.577 s / 44.2 MB |

All 326 native pictures match in every pair. On Old Town Cross, Mediana
uses the same CPU time within 1% and 44% of FFmpeg peak RSS. Its elapsed
time is 1.51× FFmpeg. The one-picture and 24-picture timings include process startup.

Earlier Mediana `3ad6d18a` reports an unsupported sample layout on these four
inputs. [Earlier diagnostics](baseline-diagnostics.jsonl)

[Measurements](measurements.jsonl) · [Frame checks](validation.jsonl) ·
[Input hashes and commands](metadata.json)

## Reconstruction and preview checks

Both decoders match the published ITU reconstruction MD5 for both Sony streams.
[Native sample digests](native-digests.jsonl)

The CLI preview at 1.25 seconds in the ten-bit MP4 matches every RGBA byte
from full-range normalization of the independently decoded luma at that
timestamp. The CLI also produces a 400×384 PNG from the twelve-bit Annex B
stream using its standard compatibility policy. [Preview check](cli-preview-validation.json)

## ITU corpus coverage

Mediana matches FFmpeg on 30 of 49 complete Range Extensions files and
all 927 native pictures in those files. The two added matches are the
eight- and twelve-bit monochrome streams. The two extended precision
differences from FFmpeg persist. The preceding comparison verifies their
published ITU digests. FFmpeg completes nine High Throughput profile streams
that Mediana stops on. Both stop on eight streams.
[Per-file ITU results](itu-coverage.jsonl)

## FATE corpus coverage

All 188 HEVC inputs retain their previous results. The two decoders match
on 163 inputs with 8,780 native pictures. Mediana stops on 23 inputs that
FFmpeg completes. Both stop on two. [Per-file FATE results](fate-coverage.jsonl)

## Before and after on previously supported streams

The two builds produce identical complete frame hash output. CPU and
elapsed time medians differ by less than 2% on both controls.

| Input | Mediana before CPU / elapsed / peak RSS | Mediana after CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| `DSLICE_B_HHI_5.bit` | 1.250 s / 1.245 s / 49.2 MB | 1.230 s / 1.237 s / 48.8 MB |
| `Main_422_10_A_RExt_Sony_1.bin` | 2.438 s / 2.436 s / 92.5 MB | 2.417 s / 2.415 s / 92.0 MB |

[Before measurements](regression-before-measurements.jsonl) · [After measurements](regression-after-measurements.jsonl) ·
[Before frame checks](regression-before-validation.jsonl) · [After frame checks](regression-after-validation.jsonl) ·
[Before commands](regression-before-metadata.json) · [After commands](regression-after-metadata.json)

[Subsequent High Throughput decoding and corpus coverage](../2026-12-10-hevc-high-throughput/README.md)

# MPEG-4 Visual fractional global translation

Progressive global translations use constant bilinear weights for a block.
`1ea0b80f` applies them across eight samples at a time and reuses the horizontal
result for the next output row. Horizontally clipped blocks use scalar sampling.
Tests cover each fractional phase from half-sample through sixteenth-sample
precision, both rounding modes and image edges, with and without SIMD.

Global-motion prediction accounted for 93 of 340 decoder leaves in the
baseline DivX 5.0 build 413 profile. After the change, `PredictTranslation`
and `PredictPlane` together account for 14 of 256 leaves. Both profiles use
18 fresh Native AOT processes pinned to CPUs 2 and 4, with randomized GDB
sampling intervals of 3–7 ms. All profiled outputs have the same framehash.
[Baseline profile](../2026-12-06-mpeg4-quarter-sample/profile-after.json) · [Current profile](profile-after.json)

## Before and after

Nine fresh-process pairs per input compare `64a79ebb` and `1ea0b80f`, both
.NET 11 Linux x64 Native AOT, on CPUs 2 and 4 of an Intel Core i5-12450H.
Input and output files are RAM-backed. The seven input sequences total
1,610 pictures. All hashes, PTS and durations match in every pair.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| DivX 5.0 build 413 | 145.9 ms / 133.3 ms / 20.1 MB | 124.4 ms / 112.5 ms / 20.1 MB |
| Packed DivX 5.0.3 | 168.1 ms / 165.9 ms / 21.0 MB | 165.2 ms / 156.8 ms / 21.2 MB |
| Synthetic affine Xvid | 10.9 ms / 9.9 ms / 18.6 MB | 10.5 ms / 9.7 ms / 18.5 MB |
| DivX 6.0 | 291.4 ms / 277.5 ms / 22.5 MB | 292.1 ms / 277.8 ms / 22.5 MB |
| Xvid with MP3 | 396.7 ms / 383.5 ms / 22.7 MB | 398.3 ms / 378.1 ms / 22.5 MB |
| Packed DivX 6.6.1 | 402.6 ms / 386.5 ms / 22.5 MB | 398.8 ms / 391.6 ms / 22.5 MB |
| FATE fragmented MP4 | 29.1 ms / 25.8 ms / 19.9 MB | 29.7 ms / 26.6 ms / 20.1 MB |

[Before/after measurements](regression-measurements.jsonl) · [Exact output validation](regression-validation.jsonl) ·
[Inputs and commands](regression-metadata.json)

## Complete decode versus FFmpeg

Nine alternating pairs use the same machine and storage. FFmpeg 6.1.1 uses
two decoder threads and one output thread. For packed DivX 5.0.3 its measured
command first copies the video to elementary MPEG-4 Visual to retrieve all
121 pictures. That copy is included in the CPU and elapsed time.

| Input | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | YUV PSNR / max Y/Cb/Cr error |
| --- | ---: | ---: | ---: |
| [DivX 5.0 build 413](https://samples.ffmpeg.org/V-codecs/DX50-DivX5/01.avi) | 151.4 ms / 117.7 ms / 58.0 MB | 124.7 ms / 110.3 ms / 19.9 MB | 61.89 dB / 5/4/5 |
| [Packed DivX 5.0.3](https://samples.ffmpeg.org/ffmpeg-bugs/m.avi) | 239.0 ms / 192.6 ms / 58.4 MB | 163.9 ms / 157.6 ms / 21.4 MB | 56.79 dB / 14/32/32 |

DivX 5.0 elapsed time is lower in seven of nine pairs. All current output
fingerprints match the preceding sample comparisons, including the last-row
differences documented for packed DivX 5.0.3.

[Process measurements](measurements.jsonl) · [Frame validation](validation.jsonl) ·
[Inputs and commands](metadata.json) · [Full sample comparison](../2026-12-06-mpeg4-quarter-sample/sample-quality.jsonl)

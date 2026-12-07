# MPEG-4 Visual quarter-sample motion compensation

On DivX 5.0 build 413, quarter-sample prediction accounted for 514 of 687
decoder leaf observations in `de019d9b`. `64a79ebb` applies the eight-tap
filter across eight samples at a time with `Vector128`. The horizontal pass
loads each clamped source row once and mirrors the block edges. The vertical
pass reuses the row addresses across columns. Tests cover all phases, image
and block edges, rounding and B-picture averaging with intrinsics on and off.
[.NET SIMD documentation](https://learn.microsoft.com/en-us/dotnet/standard/simd)

After the change, quarter-sample prediction accounts for 76 of 340 sampled
leaves. Global-motion interpolation is the largest individual leaf at 93.
The profiles use 12 and 18 fresh Native AOT processes with GDB, 3–7 ms
randomized sampling intervals and affinity to CPUs 2 and 4. Every profile
produced the same framehash digest. The timed runs use ordinary processes.
[Before profile](profile-before.json) · [After profile](profile-after.json)

## Before and after

Nine alternating fresh-process pairs per input compare `de019d9b` and
`64a79ebb` on an Intel Core i5-12450H with CPUs 2 and 4 and RAM-backed files.
Both builds are .NET 11 Linux x64 Native AOT. All 1,610 visible frame hashes,
presentation times and durations match in every pair.

| Input | Pictures | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: |
| DivX 5.0 build 413 | 239 | 376.9 ms / 367.1 ms / 20.1 MB | 142.8 ms / 136.0 ms / 20.1 MB |
| Packed DivX 5.0.3 | 121 | 416.0 ms / 412.2 ms / 21.4 MB | 170.6 ms / 166.6 ms / 21.1 MB |
| DivX 6.0 | 280 | 285.5 ms / 275.0 ms / 22.4 MB | 285.2 ms / 272.6 ms / 22.4 MB |
| Packed DivX 6.6.1 | 281 | 1,139.4 ms / 1,131.7 ms / 22.7 MB | 400.2 ms / 389.7 ms / 22.4 MB |
| Synthetic affine Xvid | 23 | 10.3 ms / 9.8 ms / 18.5 MB | 10.9 ms / 9.7 ms / 18.6 MB |
| Xvid with MP3 | 591 | 388.9 ms / 366.0 ms / 22.8 MB | 387.3 ms / 367.1 ms / 22.7 MB |
| FATE fragmented MP4 | 75 | 28.8 ms / 27.1 ms / 19.9 MB | 28.5 ms / 27.2 ms / 20.1 MB |

[Process measurements](regression-measurements.jsonl) · [Exact validation](regression-validation.jsonl) ·
[Inputs and commands](regression-metadata.json)

## Complete decode versus FFmpeg

Five alternating pairs compare the optimized build with FFmpeg 6.1.1. Both
processes use the same affinity and storage as the before-and-after series.
FFmpeg uses two decoder threads and one output thread. Packed DivX 5.0.3
and 6.6.1 need an elementary stream copy before FFmpeg decodes every coded
picture. The FFmpeg measurements include that copy and both cases compare the
complete visible YUV sequences in display order.

| Input | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | YUV PSNR / max Y/Cb/Cr error |
| --- | ---: | ---: | ---: |
| [DivX 5.0 build 413](https://samples.ffmpeg.org/V-codecs/DX50-DivX5/01.avi) | 152.8 ms / 126.0 ms / 58.1 MB | 144.0 ms / 137.3 ms / 19.9 MB | 61.89 dB / 5/4/5 |
| [Packed DivX 5.0.3](https://samples.ffmpeg.org/ffmpeg-bugs/m.avi) | 245.6 ms / 220.1 ms / 58.2 MB | 175.2 ms / 168.8 ms / 21.0 MB | 56.79 dB / 14/32/32 |
| [DivX 6.0](https://samples.ffmpeg.org/V-codecs/DX50-DivX5/divx61/divx.6.0-qpel.avi) | 457.6 ms / 392.8 ms / 61.2 MB | 298.0 ms / 283.3 ms / 22.8 MB | 55.33 dB / 3/2/1 |
| [Packed DivX 6.6.1](https://samples.ffmpeg.org/V-codecs/DX50-DivX5/divx61/divx.6.6.1-qpel.avi) | 560.5 ms / 440.4 ms / 59.8 MB | 407.7 ms / 396.7 ms / 22.4 MB | 51.67 dB / 7/2/2 |
| Synthetic affine Xvid | 35.2 ms / 37.2 ms / 56.9 MB | 10.1 ms / 12.3 ms / 18.7 MB | 59.30 dB / 2/2/2 |

[Process measurements](measurements.jsonl) · [Validation](validation.jsonl) ·
[Sample comparison](sample-quality.jsonl) · [Inputs and commands](metadata.json)

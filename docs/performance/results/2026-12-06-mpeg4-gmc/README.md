# MPEG-4 Visual global-motion decoding

The two original DivX AVIs declare two warping points. The second displacement
is zero on all 149 S-VOPs, so the effective transform is a translation.
DivX 5.0 build 413 omits one trajectory marker and uses a different displacement
scale. The synthetic packed Xvid stream uses nonzero affine displacements on
all ten S-VOPs. [DivX trajectory reference](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/mpeg4videodec.c#L424-L498) ·
[Xvid fixture and generation commands](../../../../tests/Mediana.Codecs.Mpeg4Visual.Tests/Data/README.md)

## Complete decode

Five alternating fresh-process pairs use an Intel Core i5-12450H, CPUs 2 and 4,
and RAM-backed inputs and outputs. Mediana `de019d9b` uses .NET 11 Linux x64
Native AOT. FFmpeg 6.1.1 uses two decoder threads and one output thread.
Each decoder produces the full visible YUV sequence and hashes each picture.

| Original input | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | YUV PSNR / max Y/Cb/Cr error |
| --- | ---: | ---: | ---: | ---: |
| [DivX 5.0 build 413, 320 × 240](https://samples.ffmpeg.org/V-codecs/DX50-DivX5/01.avi) | 239 | 154.7 ms / 117.0 ms / 57.9 MB | 380.6 ms / 368.6 ms / 20.2 MB | 61.89 dB / 5/4/5 |
| [Packed DivX 5.0.3, 640 × 360](https://samples.ffmpeg.org/ffmpeg-bugs/m.avi) | 121 | 238.8 ms / 186.3 ms / 58.2 MB | 409.4 ms / 402.9 ms / 21.5 MB | 56.79 dB / 14/32/32 |
| Synthetic Xvid, 96 × 64 | 23 | 34.1 ms / 34.5 ms / 57.0 MB | 10.9 ms / 9.8 ms / 18.6 MB | 59.30 dB / 2/2/2 |

Direct FFmpeg reading displays 116 pictures from the packed DivX 5.0.3 AVI.
Its 121-picture reference first copies video to a temporary elementary stream
and then decodes it. The measured time and CPU include both steps. Peak RSS
is the highest value across the sequential stages. The elementary stream
provides the picture sequence for comparison. All 117 sample errors larger
than eight codes are on the last visible row of six pictures.

Mediana's relative PTS and durations agree exactly with the coded VOP clock
and AVI tail duration on all three inputs. FFmpeg's original AVI timing for
DivX 5.0 build 413 starts two AVI frame periods later and uses the nominal AVI
cadence. After origin normalization, the largest PTS difference is 118.3 μs.
The synthetic Xvid agrees exactly after adjusting the start offset.

[Measurements](measurements.jsonl) · [Frame validation](validation.jsonl) ·
[Inputs and commands](metadata.json) · [Sample comparison](sample-quality.jsonl) ·
[Coded VOP timing](coded-clock.jsonl)

## Regression checks

All visible frame hashes, presentation times and durations agree across the
three new inputs before and after reusing the half-sample motion kernel.
Two additional AVI inputs also match their outputs from `99ddabd6`.

[Measurements](regression-measurements.jsonl) · [Frame validation](regression-validation.jsonl) ·
[Inputs and commands](regression-metadata.json)

Fifteen additional pairs compare global-motion translation in `45e70188` and
`de019d9b`. The latter keeps its motion vector for the whole picture and reuses
the half-sample kernel where the translation falls on that grid. All hashes and
timings still match. Complete decode changes by roughly one percent on these
inputs.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| DivX 5.0 build 413 | 363.5 ms / 355.7 ms / 20.1 MB | 368.1 ms / 360.3 ms / 19.9 MB |
| Packed DivX 5.0.3 | 408.3 ms / 405.3 ms / 21.2 MB | 407.9 ms / 402.2 ms / 21.4 MB |

[Measurements](translation-measurements.jsonl) · [Frame validation](translation-validation.jsonl) ·
[Inputs and commands](translation-metadata.json)

# Progressive ProRes 422 Standard encoding to QuickTime MOV

[Video reports](../../reports-video.md) · [ProRes API](../../../prores.md) ·
[Decoder and original encoder reference](../2026-12-06-prores-corpus/README.md)

The encoder takes limited-range planar 10-bit 4:2:2 input and applies
the standard ProRes quantization matrix with a fixed slice index.
It stores independently decodable video frames in an indexed QuickTime
`apcn` track. Mediana `3ece58db` loads and centers complete interior
blocks in vector lanes before applying the same DCT as `6bfe0cb6`.
All before and after MOV hashes are equal at the same quantizer.
[SMPTE RDD 36:2022, sections 5–7](https://pub.smpte.org/doc/rdd36/20220909-pub/rdd36-2022.pdf)

## Complete encode timing

Each input uses three rotated fresh-process repetitions on the same two
physical cores of an Intel Core i5-12450H. Mediana uses one encoding thread
in .NET 11 Native AOT. FFmpeg 6.1.1 uses two `prores_ks` threads and
profile 2. Timing includes input reading, encoding and the complete MOV
write. Independent decoding and quality comparison run afterward.

Values are median CPU seconds / elapsed seconds / peak RSS in decimal MB.

| Input / target | FFmpeg | Mediana before | Mediana after | Mediana CPU change |
| --- | ---: | ---: | ---: | ---: |
| Xiph Aerial, 1280×720 at 30 fps / PSNR | 31.274 / 16.065 / 81.8 | 3.909 / 4.141 / 24.5 | 3.538 / 3.537 / 24.4 | -9.5% |
| Xiph Aerial, 1280×720 at 30 fps / size | 31.274 / 16.065 / 81.8 | 3.974 / 3.973 / 25.6 | 3.908 / 4.359 / 25.7 | -1.7% |
| Xiph Dancers, 960×540 at 24 fps / PSNR | 2.808 / 2.726 / 68.9 | 0.935 / 1.593 / 16.3 | 0.791 / 0.957 / 16.1 | -15.4% |
| Xiph Dancers, 960×540 at 24 fps / size | 2.808 / 2.726 / 68.9 | 0.720 / 0.719 / 20.1 | 0.715 / 0.714 / 20.1 | -0.7% |

## Quality and compressed size

For each input, select Mediana's nearest measured setting separately for
decoded PSNR and for video payload size. The columns below report the
complete MOV size and native decoded quality against the same source.
Pairs give **Mediana / FFmpeg**.

| Input / target | Mediana quantization index | MOV bytes | PSNR dB | SSIM |
| --- | ---: | ---: | ---: | ---: |
| Xiph Aerial, 1280×720 at 30 fps / PSNR | 46 | 43,091,440 / 56,880,779 | 40.560 / 40.641 | 0.966192 / 0.970636 |
| Xiph Aerial, 1280×720 at 30 fps / size | 32 | 56,556,542 / 56,880,779 | 43.040 / 40.641 | 0.978304 / 0.970636 |
| Xiph Dancers, 960×540 at 24 fps / PSNR | 8 | 8,668,260 / 9,773,495 | 53.583 / 53.425 | 0.995513 / 0.995490 |
| Xiph Dancers, 960×540 at 24 fps / size | 7 | 9,812,800 / 9,773,495 | 54.562 / 53.425 | 0.996409 / 0.995490 |

## Independent output checks

FFprobe identifies Standard `apcn` video in `yuv422p10le` in every file.
Complete picture counts and relative presentation clocks match the sources.
Each Mediana output is decoded with both Mediana and FFmpeg, and their
10-bit planes are compared after accounting for FFmpeg's clipping range
of 4 through 1019. Repeated encodes reproduce the verified file hashes.

| Input / target | Decoded pictures | Compared samples | Maximum difference |
| --- | ---: | ---: | ---: |
| Xiph Aerial, 1280×720 at 30 fps / PSNR | 180 | 331,776,000 | 1 |
| Xiph Aerial, 1280×720 at 30 fps / size | 180 | 331,776,000 | 1 |
| Xiph Dancers, 960×540 at 24 fps / PSNR | 48 | 49,766,400 | 1 |
| Xiph Dancers, 960×540 at 24 fps / size | 48 | 49,766,400 | 1 |

[Process measurements](measurements.jsonl) · [Earlier Mediana runs](before-after-measurements.jsonl) ·
[Native samples, quality and timelines](validation.jsonl) · [Calibration](calibration.jsonl) · [Builds and settings](metadata.json)

## Reproduction

Prepare Aerial according to the [shared six-second 720p30 input](../2026-12-06-video-formats/README.md#xiph-aerial-input-preparation).
For Xiph Chimera Dancers use its 4096×2160 60 fps Y4M, the first two
seconds, and the filter `crop=3840:2160,scale=960:540:flags=area,fps=24,format=yuv422p10le`.
Write YUV4MPEG2 using `-strict -1` and check both source digests in the manifest.
Build `Mediana.OperationComparison` twice in Linux x64 Release Native AOT,
run `prores-encode INPUT OUTPUT FRAME_COUNT QUANTIZATION_INDEX`, and use
the recorded FFmpeg command on the same cores. Verify picture clocks
with FFprobe and compare decoded native YUV422P10 with the source.

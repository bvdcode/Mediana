# Motion JPEG encoding to indexed AVI

[Video reports](../../reports-video.md) · [AVI contracts](../../../avi.md#motion-jpeg-output) ·
[Motion JPEG](../../../mjpeg.md)

The input is already full-range planar 8-bit JPEG data. Mediana reads its
components directly and writes one baseline sequential JPEG picture per AVI
chunk. The writer stores the exact frame interval and indexes all pictures
in `idx1`. The timed operations include reading raw input, encoding, writing
AVI and completing its index and headers.

## Complete encodes

Three fresh-process triplets rotate order on logical CPU 6 of an Intel Core
i5-12450H. Mediana uses .NET 11 Linux x64 Native AOT and FFmpeg uses one encoder
thread. Both compute PSNR on all decoded native components against the same
raw input. The AVI packet clock is exact through the last picture in every run.
Every optimized Mediana output is byte-identical to its initial equivalent.

Entries are medians in CPU seconds / elapsed seconds / peak RSS in decimal MB.
The AVX path transposes the intermediate 8×8 DCT values in vectors. The
entropy scan consumes transposed quantized coefficients directly on every ISA.

| Input | Frames | Mediana `fffd0929` | Mediana `ef7ac05c` | FFmpeg 6.1.1 | Mediana CPU change |
| --- | ---: | ---: | ---: | ---: | ---: |
| Xiph Aerial, 720p30 4:2:0 | 180 | 2.326 / 2.326 / 17.8 | 2.135 / 2.136 / 18.0 | 1.070 / 1.090 / 69.5 | -8.2% |
| Xiph Dancers, 540p24 4:2:2 | 48 | 0.314 / 0.315 / 14.4 | 0.264 / 0.264 / 14.3 | 0.105 / 0.106 / 61.0 | -16.1% |

## Independent verification and profiling

Native AOT opens both completed AVIs and decodes all 228 pictures to
RGBA frame hashes with exact presentation clocks and durations. FFmpeg
independently decodes both encoders' outputs for the component quality
measurements. The AVI regression tests cover all four sampling modes,
odd dimensions, backpressure and exact AVI packet timing.
[Native AOT round trips](native-roundtrip.jsonl)

Two separate Aerial encodes per build sample the process at a nominal
2,503 µs CPU interval. The JPEG forward transform accounts for 413 of
1,867 leaf samples before the change and 298 of 1,834 afterward.
The entropy scan and bit writer account for 984 samples in the updated
build. All four encoded files match. [Profile data](profile.json)

## Quality and size

Mediana quality is calibrated to the reference's decoded PSNR. Quality and
quantizer numbers are distinct scales. Table pairs show Mediana / FFmpeg.

| Input | Quality / quantizer | AVI bytes | PSNR dB | SSIM | Mediana size change |
| --- | ---: | ---: | ---: | ---: | ---: |
| Xiph Aerial, 720p30 4:2:0 | 80 / 5 | 36,694,690 / 28,262,920 | 36.511 / 36.495 | 0.950618 / 0.946590 | +29.8% |
| Xiph Dancers, 540p24 4:2:2 | 81 / 3 | 1,251,908 / 818,278 | 46.270 / 46.260 | 0.974781 / 0.975152 | +53.0% |

The nearest measured file-size calibration points give the following quality.

| Input | Mediana quality | AVI bytes | PSNR dB |
| --- | ---: | ---: | ---: |
| Xiph Aerial, 720p30 4:2:0 | 70 | 28,530,872 / 28,262,920 | 35.080 / 36.495 |
| Xiph Dancers, 540p24 4:2:2 | 57 | 817,152 / 818,278 | 45.020 / 46.260 |

[Process measurements](measurements.jsonl) · [Before and after measurements](before-after-measurements.jsonl) ·
[Full output checks](validation.jsonl) · [Commands and builds](metadata.json) · [Quality calibration](calibration.jsonl)

## FFmpeg Huffman control

At unchanged quantizers, FFmpeg's standard Huffman tables produce 29,522,846
bytes on Aerial and 1,046,312 bytes on Dancers. Its optimized tables produce
28,262,920 and 818,278 bytes. Decoded PSNR and SSIM are equal for the two
Huffman modes on each input. [Huffman control](reference-entropy-control.jsonl)

## Reproduction

Generate [Aerial](../2026-12-06-video-formats/README.md#xiph-aerial-input-preparation)
with the recorded Y4M preparation and convert to full 4:2:0 with
`-filter_threads 2 -vf format=yuvj420p -f rawvideo`. The exact raw SHA-256
matches the [original reference](../2026-12-06-mjpeg-idct/README.md#encoder-reference).

Generate [Dancers](../2026-12-06-mjpeg-idct/README.md#inputs) with the same
crop, scale, frame rate and `format=yuvj422p`, and write rawvideo instead of
AVI. The [manifest](metadata.json) records dimensions, pixel layout, clocks,
quality settings, source digests and timed commands. Decode both AVIs with
FFmpeg and score all native pictures against the input in presentation order.

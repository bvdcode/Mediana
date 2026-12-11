# AV1 Main inter encoding on Xiph and UVG

[Encoding workloads](../../video-encoding.md) · [AV1 reports](../../reports-av1.md) ·
[Independent-picture baseline](../2026-12-10-av1-quantized-encode/README.md)

The encoder uses periodic key pictures and predicts 8×8 blocks from the
previous reconstructed picture. It chooses between spatial prediction and
bounded integer-pixel motion in the luma plane. The tested input is eight-bit
YUV 4:2:0. Each process reads the source Y4M and writes a faststart MP4.
Three fresh-process repetitions run each workload on one performance core.
The workloads use separate physical cores and a shared filesystem cache.

## Comparison with libaom

Calibrate the Mediana quantizer separately for the closest decoded PSNR and
compressed video payload. Values are medians in libaom / Mediana inter order.

| Source / target | Mediana inter Q | CPU s | Elapsed s | Peak RSS MB | Payload bytes | MP4 bytes | PSNR dB | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Xiph Foreman, 352×288 / PSNR | 59 | 20.72 / 3.63 | 20.87 / 3.65 | 70.3 / 15.2 | 1,328,981 / 5,075,584 | 1,331,075 / 5,079,958 | 42.346 / 42.368 | 0.977824 / 0.976199 |
| Xiph Foreman, 352×288 / size | 154 | 20.72 / 2.42 | 20.87 / 2.44 | 70.3 / 14.8 | 1,328,981 / 1,342,230 | 1,331,075 / 1,346,604 | 42.346 / 33.703 | 0.977824 / 0.902224 |
| Xiph Ducks Take Off, 1280×720 / PSNR | 122 | 39.59 / 9.59 | 39.60 / 10.54 | 224.2 / 21.8 | 2,701,053 / 11,892,854 | 2,702,347 / 11,894,813 | 35.047 / 35.081 | 0.940267 / 0.938034 |
| Xiph Ducks Take Off, 1280×720 / size | 191 | 39.59 / 6.86 | 39.60 / 6.95 | 224.2 / 22.3 | 2,701,053 / 2,697,463 | 2,702,347 / 2,699,422 | 35.047 / 29.290 | 0.940267 / 0.831433 |
| UVG Bosphorus, 1920×1080 / PSNR | 101 | 46.58 / 16.81 | 46.59 / 17.13 | 370.0 / 27.4 | 1,425,236 / 9,606,599 | 1,426,598 / 9,608,802 | 42.044 / 41.990 | 0.967547 / 0.963552 |
| UVG Bosphorus, 1920×1080 / size | 219 | 46.58 / 12.62 | 46.59 / 12.82 | 370.0 / 30.1 | 1,425,236 / 1,418,741 | 1,426,598 / 1,420,944 | 42.044 / 33.718 | 0.967547 / 0.863876 |

## Mediana independent-picture comparison

Both operations use the same compiled binary. The first version uses a key
picture interval of one and reproduces the previous baseline MP4 fingerprints.
Values are medians in Mediana intra / Mediana inter order.

| Source / target | Mediana inter Q | CPU s | Elapsed s | Peak RSS MB | Payload bytes | MP4 bytes | PSNR dB | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Xiph Foreman, 352×288 / PSNR | 59 | 2.99 / 3.63 | 3.13 / 3.65 | 14.8 / 15.2 | 6,206,652 / 5,075,584 | 6,212,206 / 5,079,958 | 42.304 / 42.368 | 0.976820 / 0.976199 |
| Xiph Ducks Take Off, 1280×720 / PSNR | 122 | 6.99 / 9.59 | 7.18 / 10.54 | 15.7 / 21.8 | 10,426,082 / 11,892,854 | 10,428,437 / 11,894,813 | 35.070 / 35.081 | 0.937590 / 0.938034 |
| UVG Bosphorus, 1920×1080 / PSNR | 101 | 11.17 / 16.81 | 11.17 / 17.13 | 19.0 / 27.4 | 8,511,636 / 9,606,599 | 8,514,311 / 9,608,802 | 42.085 / 41.990 | 0.963620 / 0.963552 |

## Verification and reproduction

FFmpeg/libdav1d and Mediana agree on every decoded native frame for each
Mediana output. FFprobe checks frame count and presentation times against
the source. PSNR and SSIM compare every decoded frame with the original.
Later repetitions reproduce the independently verified MP4 fingerprints.

[Measurements](measurements.jsonl) · [Output verification](validation.jsonl) ·
[Calibration](calibration.jsonl) · [Build and settings](metadata.json)

Use the same [normalized inputs and libaom commands](../2026-12-10-av1-quantized-encode/README.md#reproduction).
Pass the measured key-picture interval to the Mediana operation. Use an
interval of one for the independent-picture control.

```sh
taskset -c "$cpu" /usr/bin/time -f '%e %U %S %M' av1-benchmark/Mediana.OperationComparison \
  av1-encode input.y4m mediana.mp4 "$frames" "$quantizer" "$key_interval"
```

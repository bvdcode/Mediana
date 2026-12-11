# AV1 Main encoding with quarter-sample motion

[AV1 reports](../../reports-av1.md) · [Video encoding workloads](../../video-encoding.md) ·
[Original whole-sample comparison](../2026-12-10-av1-inter-encode/README.md)

The Mediana encoder estimates half- and quarter-sample candidates with bilinear
interpolation after its integer search. It checks the selected candidate and the
fractional spatial predictor with the AV1 interpolation filter and reuses the
winning filtered luma block. The AV1 stream uses quarter-sample precision.
[AV1 specification](https://aomediacodec.github.io/av1-spec/#uncompressed-header-semantics) ·
[libaom motion search](https://aomedia.googlesource.com/aom/+/refs/tags/v3.8.2/av1/encoder/mcomp.c)

Mediana `b7006127` and `df6906d5` use .NET 11 Linux x64 Native AOT. Each input
has three fresh-process series pinned to one logical CPU on an Intel Core
i5-12450H. Order alternates between series. The one-thread libaom reference uses
the same settings and inputs as the [previous comparison](../2026-12-10-av1-inter-encode/README.md#verification-and-reproduction).
Other corpus work ran on a separate physical core during part of the series.
Both Mediana versions use the same GOP as libaom for each input. Mediana's
quantizer is chosen separately to approach libaom's decoded PSNR and compressed
video payload. The displayed PSNR and SSIM compare all decoded pictures with
the corresponding original Y4M. The complete MP4 includes its container overhead.

## Reference and Mediana results

Each cell lists quantizer / median CPU seconds / median elapsed seconds /
median peak RSS in decimal MB / video payload bytes / MP4 bytes / PSNR dB / SSIM.

| Input / target | libaom | Mediana whole-sample | Mediana quarter-sample |
| --- | ---: | ---: | ---: |
| Xiph Foreman, 352×288 / PSNR | — / 19.24 / 19.31 / 69.7 / 1,328,981 / 1,331,075 / 42.346 / 0.977824 | 59 / 3.50 / 3.52 / 15.3 / 5,075,584 / 5,079,958 / 42.368 / 0.976199 | 64 / 3.85 / 4.00 / 15.2 / 3,563,720 / 3,568,094 / 42.375 / 0.976488 |
| Xiph Foreman, 352×288 / size | — / 19.24 / 19.31 / 69.7 / 1,328,981 / 1,331,075 / 42.346 / 0.977824 | 154 / 2.38 / 2.39 / 15.1 / 1,342,230 / 1,346,604 / 33.703 / 0.902224 | 136 / 2.94 / 3.20 / 15.2 / 1,334,720 / 1,339,094 / 36.315 / 0.930928 |
| Xiph Ducks Take Off, 1280×720 / PSNR | — / 38.08 / 38.09 / 223.9 / 2,701,053 / 2,702,347 / 35.047 / 0.940267 | 122 / 10.06 / 10.35 / 21.4 / 11,892,854 / 11,894,813 / 35.081 / 0.938034 | 126 / 11.03 / 11.06 / 21.2 / 9,669,856 / 9,671,815 / 35.035 / 0.935681 |
| Xiph Ducks Take Off, 1280×720 / size | — / 38.08 / 38.09 / 223.9 / 2,701,053 / 2,702,347 / 35.047 / 0.940267 | 191 / 6.87 / 7.00 / 22.4 / 2,697,463 / 2,699,422 / 29.290 / 0.831433 | 189 / 7.65 / 7.65 / 22.4 / 2,736,172 / 2,738,131 / 29.555 / 0.836659 |
| UVG Bosphorus, 1920×1080 / PSNR | — / 48.28 / 48.57 / 369.3 / 1,425,236 / 1,426,598 / 42.044 / 0.967547 | 101 / 19.66 / 19.67 / 27.5 / 9,606,599 / 9,608,802 / 41.990 / 0.963552 | 107 / 21.84 / 21.92 / 27.9 / 7,928,771 / 7,930,974 / 42.077 / 0.964019 |
| UVG Bosphorus, 1920×1080 / size | — / 48.28 / 48.57 / 369.3 / 1,425,236 / 1,426,598 / 42.044 / 0.967547 | 219 / 13.55 / 13.55 / 30.4 / 1,418,741 / 1,420,944 / 33.718 / 0.863876 | 219 / 14.11 / 14.13 / 30.5 / 1,442,462 / 1,444,665 / 33.772 / 0.864483 |

## Change within Mediana

| Input / target | Payload change | PSNR change, dB | Median CPU change |
| --- | ---: | ---: | ---: |
| Xiph Foreman / PSNR | -29.8% | +0.006 | +10.0% |
| Xiph Foreman / size | -0.6% | +2.613 | +23.5% |
| Xiph Ducks Take Off / PSNR | -18.7% | -0.046 | +9.6% |
| Xiph Ducks Take Off / size | +1.4% | +0.266 | +11.4% |
| UVG Bosphorus / PSNR | -17.5% | +0.087 | +11.1% |
| UVG Bosphorus / size | +1.7% | +0.053 | +4.1% |

FFmpeg/libdav1d and Mediana agree on all native frame hashes for every Mediana
output. Frame counts and relative presentation times match the original Y4M
sequences. Both later repetitions reproduce each independently verified output
file bit for bit.

[Process measurements](measurements.jsonl) · [Whole-sample measurements](whole-sample-measurements.jsonl) ·
[Frame and quality verification](validation.jsonl) · [Calibration](calibration.jsonl) ·
[Builds, inputs and indexing](metadata.json)

## Reproduction

Use the source preparation and the libaom commands from the
[whole-sample run](../2026-12-10-av1-inter-encode/README.md#verification-and-reproduction).
Build `Mediana.OperationComparison` in Release for `linux-x64` with .NET 11
Native AOT at each revision. For each source pin the process to the same core
and run `Mediana.OperationComparison av1-encode INPUT OUTPUT FRAME_COUNT QINDEX GOP`.
Use the quantizers, cores and GOP values in [the run metadata](metadata.json).
Run the before, after and libaom commands as separate processes, alternating
order. Measure process CPU, elapsed time and peak RSS. Read compressed packet
sizes with `ffprobe` and compare native frame hashes, timestamps, PSNR and SSIM.

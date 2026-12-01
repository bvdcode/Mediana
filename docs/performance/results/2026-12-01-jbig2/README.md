# Native AOT JBIG2 performance

A PNG preview keeps JBIG2 samples packed if presentation preserves the decoded
page and the encoder accepts one-bit input. The PNG palette maps clear bits to
white and set bits to black. Presentation can convert packed samples to RGBA32
when resizing or applying a display transform.

Intel Core i5-12450H, Linux x64, CPU affinity `0,6`. Medians of 15 alternating
fresh processes per engine, including input read and PNG write. Each cell is
elapsed milliseconds / total CPU milliseconds / peak resident MiB. All decoded
PNG pixels match across engines for the standalone images. The first rendered
PDF page matches before and after, including all RGB and alpha samples.

| Input | Mediana before | Mediana after | jbig2dec 0.20 |
| --- | ---: | ---: | ---: |
| Text and rules, 2048×3072 | 156.19 / 156.04 / 48.38 | 25.30 / 21.22 / 25.00 | 14.06 / 12.64 / 3.75 |
| Long runs and rules, 4099×3073 | 212.94 / 214.22 / 74.97 | 23.03 / 22.37 / 28.27 | 13.86 / 12.57 / 4.29 |
| Dense transitions, 1537×769 | 165.44 / 164.12 / 29.75 | 34.71 / 33.50 / 23.57 | 24.23 / 23.62 / 2.91 |
| PDF first page, 794×1123 | 832.80 / 804.67 / 270.75 | 564.35 / 563.74 / 273.75 | — |

The `--version` control took 11.58 / 11.38 / 18.38 for Mediana and
2.00 / 1.66 / 2.25 for jbig2dec, in the same units. Full PDF rendering uses
the Mediana CLI. The PDF mask is compared separately through both codec APIs.

Decoder-only CPU milliseconds per page, with the compressed input already in
memory and packed output. Each result is the median of seven repeated batches.

| Input | Mediana before | Mediana after | jbig2dec 0.20 |
| --- | ---: | ---: | ---: |
| Text and rules, MMR | 69.46 | 4.32 | 7.21 |
| Long runs and rules, MMR | 110.17 | 2.84 | 2.88 |
| Dense transitions, MMR | 77.09 | 15.10 | 19.03 |
| Embedded PDF mask, 2481×3508 | 125.81 | 5.38 | 4.74 |

All four packed bitmaps match the reference. The original standalone PNG fell
from 290,529 to 12,004 bytes. The packed bitmap occupies 786,432 bytes. The RGBA
frame occupied 25,165,824 bytes. On that input, an instrumented process measured about
0.5 ms to read the file and 2.8 ms for PNG compression and writes. The earlier
RGBA route spent about 23 ms expanding the pixels and 47 ms encoding and writing
them in the same stage measurement.

The original baseline used revision `9e51f1f` and the
[media comparison runner](../../../../benchmarks/Mediana.MediaComparison/README.md). The
`jbig2-scan` case consumes `scan-mmr.jb2`, SHA-256
`b7020011b01aae814faf677b60e4c634f56171f42d1238c58c2dbd04cf4da27c`.
The [previous results](../2026-12-01-refresh/README.md) preserve
the original report. The original-scan [measurements](measurements.jsonl) and
[pixel checks](validation.jsonl) record every run in this comparison.

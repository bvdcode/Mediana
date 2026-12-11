# AV1 chroma-from-luma at picture edges

[AV1 reports](../../reports-av1.md) · [Argon archive coverage](../2026-12-10-av1-argon-inventory/README.md)

Directional intra edge filtering uses the coded sample extent. The prediction
still reconstructs the full luma transform, including its padding. Chroma-from-luma
uses that full transform when computing the local luma average.
[AV1 directional intra prediction](https://aomediacodec.github.io/av1-spec/#directional-intra-prediction-process) ·
[AV1 chroma-from-luma prediction](https://aomediacodec.github.io/av1-spec/#predict-chroma-from-luma-process)

On the Professional 12-bit 4:4:4 stream `test13776`, the old decoder extended
the left-edge filter past row 175 in the 202×174 coded picture. The resulting
32×32 luma transform had 59 different samples in its padding. This lowered
the Q3 luma average from 17,584 to 17,582 and changed 230 samples in the V
prediction before loop filtering. The fourth and fifth shown pictures differed
from the reference. After the fix all nine shown pictures match the packaged
Argon digest and `aomdec` 3.8.2 byte for byte.

The same change corrects ten previously differing Core streams across all
three AV1 profiles. Their 118 shown pictures match the packaged digests and
`aomdec`. The largest of the ten inputs is 14,813,544 encoded bytes.
[Earlier output checks](targeted-before.jsonl) · [Fixed output checks](targeted-after.jsonl) ·
[Run metadata](targeted-after.metadata.json)

## Paired decode

Seven alternating fresh-process pairs use logical CPU 6 on an Intel Core
i5-12450H. Mediana runs as Linux x64 .NET 11 Native AOT at `43b3173c`.
`aomdec` 3.8.2 decodes with one thread. Both engines read the original Annex B
streams to EOF, emit every shown spatial layer at operating point zero and
write native samples. The original streams have no container timestamps.
Values are medians.

| Input | Pictures | Output bytes | aomdec CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| `test13776` | 9 | 1,841,412 | 13.33 ms / 13.77 ms / 21.88 MB | 31.75 ms / 32.29 ms / 15.99 MB |
| `test7113` | 9 | 49,141,272 | 234.48 ms / 267.10 ms / 162.61 MB | 1,078.60 ms / 1,079.07 ms / 74.45 MB |

Every output byte matches in all pairs.
[Measurements](measurements.jsonl) · [Validation](validation.jsonl) ·
[Commands and input hashes](metadata.json)

## Before and after

Seven further alternating pairs use decoder revision `c1b4f570` and the same output
operation. The comparison of `test13776` records the 710 corrected output
bytes. Every byte of the High-profile control matches across builds.

| Input | Earlier CPU / elapsed / peak RSS | Fixed CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| `test13776` | 31.53 ms / 31.99 ms / 15.99 MB | 30.07 ms / 30.53 ms / 15.99 MB |
| `test7113` | 1,047.01 ms / 1,066.63 ms / 74.32 MB | 1,062.01 ms / 1,090.85 ms / 74.32 MB |

The CPU ranges overlap on both inputs. All 607 AV1 tests pass, including a
regression that reconstructs both padded directions of a 12-bit luma transform.
[Measurements](before-after-measurements.jsonl) ·
[Validation](before-after-validation.jsonl) · [Commands](before-after-metadata.json)

# AV1 motion vectors at order-hint wraparound

[AV1 decode comparisons](../../video-av1.md) · [Earlier Argon OBU results](../2026-12-06-av1-redundant-header/README.md)

AV1 stores the last motion vector in list order whose reference precedes the
source frame and whose components fit the storage limit. Projection then
checks that the signed source-to-reference distance is positive and within
range. Exactly half the circular order-hint range is negative in both
directions. If the selected vector cannot be projected, the compact saved
field leaves the sample invalid.
[AV1 projection, section 7.9.2](https://aomediacodec.github.io/av1-spec/av1-spec.pdf#page=226) ·
[AV1 motion storage, section 7.19](https://aomediacodec.github.io/av1-spec/av1-spec.pdf#page=360)

The earlier Mediana build rejected `test12319_12313_12198.obu` during tile
entropy decoding. With the corrected field, all 15 visible pictures match
the packaged Argon MD5 and the 4,721,912 bytes emitted by AOMedia `aomdec`.
All 15 original low-overhead inputs still preserve their 119 temporal units.
Twelve streams match the packaged digests for all 92 visible pictures.
[Coverage, input hashes and digests](argon-verification.jsonl)

## Paired decode

Five fresh-process pairs decode the complete 384,630-byte Argon input to
native YUV. Mediana uses .NET 11 Native AOT at `c95ebb9f`. `aomdec` 3.8.2
uses one decoder thread. The pairs run on logical CPUs 2 and 4 of an Intel
Core i5-12450H. The stream supplies no container timestamps. Values are medians.

| Decoder | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| `aomdec` | 0.133 s | 0.133 s | 50.7 MB |
| Mediana | 0.632 s | 0.628 s | 31.1 MB |

[Measurements](measurements.jsonl) · [Byte comparisons](validation.jsonl) ·
[Commands and input hash](metadata.json)

## Bosphorus regression

Three fresh-process pairs decode and hash all 120 UVG Bosphorus OBU pictures
on the same cores. The earlier build is `48fec76f`. Every native frame hash
matches.

| Mediana build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Earlier | 11.782 s | 11.780 s | 68.0 MB |
| Corrected motion field | 11.819 s | 11.816 s | 68.0 MB |

[Measurements](regression-measurements.jsonl) ·
[Frame comparisons](regression-validation.jsonl) · [Commands](regression-metadata.json)

## Scalable streams

The remaining three streams require operating-point selection and decoding
of nonzero temporal or spatial layers. `aomdec` reproduces all three packaged
digests at operating point 0 with `--all-layers`. Using the base-layer-only
operating point gives a distinct, independently reproducible output for each.

| Argon stream | First operating-point mask | Base-only point | Visible pictures at point 0 / base-only |
| --- | --- | ---: | ---: |
| `test12153.obu` | `0x404` | 8 | 2 / 1 |
| `test12294.obu` | `0x307` | 5 | 11 / 2 |
| `test12297.obu` | `0x99f` | 31 | 5 / 1 |

[Operating-point reference outputs](scalability-reference.jsonl)

[Follow-up Mediana results for the scalable streams](../2026-12-06-av1-scalability/README.md)

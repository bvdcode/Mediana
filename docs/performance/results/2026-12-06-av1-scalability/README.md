# Scalable AV1 on Argon

[AV1 profiles and scalability](../../video-av1-profiles.md) · [AV1 order-hint results](../2026-12-06-av1-motion-order-hint/README.md)

## Coverage

The decoder selects a sequence operating point by index and applies its
temporal and spatial masks to extended OBUs. At each temporal unit it can
return the last shown picture or every shown spatial layer, in order. Layered
output carries the input packet timing. The Argon elementary streams carry
no container timestamps.
[AV1 OBU selection, section 5.3.1](https://aomediacodec.github.io/av1-spec/av1-spec.pdf#page=39)

All 15 low-overhead streams in Argon 2.1.1 reach EOF, preserve the 119 input
temporal units byte for byte and match the packaged YUV digests for all 110
visible pictures. The scalable streams were also verified against AOMedia
`aomdec` 3.8.2 with the default view and a base-only operating point.

| Stream | Point 0 mask | Visible pictures, all layers / last layer | Base-only point | Base pictures |
| --- | ---: | ---: | ---: | ---: |
| `test12153.obu` | `0x404` | 2 / 2 | 8 | 1 |
| `test12294.obu` | `0x307` | 11 / 8 | 5 | 2 |
| `test12297.obu` | `0x99f` | 5 / 3 | 31 | 1 |

[Corpus coverage](argon-verification.jsonl) · [Output checks by operating point and mode](scalability-verification.jsonl)

## Paired decode

Five fresh-process pairs per case use logical CPUs 2 and 4 of an Intel
Core i5-12450H. Mediana uses .NET 11 Native AOT at `bd1dd514` and
`aomdec` 3.8.2 uses one decoder thread. Both read the complete original
stream and write the same native YUV bytes. Output hashing and comparison
take place after the process measurements. Values are medians.

| Stream and operating point | Output bytes | `aomdec` CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: |
| `test12153`, point 0, all shown layers | 1,248 | 2.86 ms / 3.12 ms / 7.9 MB | 5.85 ms / 5.90 ms / 14.3 MB |
| `test12294`, point 0, all shown layers | 23,450,826 | 0.300 s / 0.300 s / 146.0 MB | 1.031 s / 1.028 s / 44.8 MB |
| `test12297`, point 0, all shown layers | 33,810,008 | 0.522 s / 0.522 s / 197.3 MB | 2.049 s / 2.046 s / 65.9 MB |
| `test12297`, point 31, base layer | 2,243,780 | 32.10 ms / 32.39 ms / 45.1 MB | 52.62 ms / 50.32 ms / 27.5 MB |

[Measurements](measurements.jsonl) · [Byte comparisons](validation.jsonl) · [Commands and input hashes](metadata.json)

## Single-layer regression

Three fresh-process pairs compare Mediana at `c95ebb9f` and `59d9257a`
on 120 UVG Bosphorus OBU pictures. Both processes use logical CPUs 2 and 4
of an Intel Core i5-12450H with .NET 11 Native AOT. All 120 native frame hashes
match in each pair. Median process measurements follow.

| Build | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| Earlier | 11.893 s | 11.890 s | 68.2 MB |
| With operating-point selection | 12.101 s | 12.097 s | 68.0 MB |

[Measurements](regression-measurements.jsonl) · [Frame comparisons](regression-validation.jsonl) · [Commands](regression-metadata.json)

## Native YUV measurement path

Three matched `test12297` point 0 all-layer runs compare the earlier writer
with the writer that leaves hashing to post-run validation. All 33,810,008
output bytes match in each pair. Median CPU changes from 2.073 to 2.047 s,
elapsed time from 2.069 to 2.040 s and peak RSS from 72.1 to 70.3 MB.
[Measurements](yuv-regression-measurements.jsonl) ·
[Byte comparisons](yuv-regression-validation.jsonl) · [Commands](yuv-regression-metadata.json)

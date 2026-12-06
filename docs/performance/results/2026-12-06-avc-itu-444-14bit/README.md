# H.264 14-bit 4:4:4 on ITU Professional Profiles

[Annex B comparisons](../../video-avc-annexb.md) ·
[Professional Profiles inventory](../2026-12-06-avc-itu-professional/README.md)

Mediana `34b2fffa` decodes 14-bit 4:4:4 with jointly coded colour planes through
the existing high-precision reconstruction path. Matrix coefficient zero selects
native G/B/R. Other matrix coefficients select native Y/Cb/Cr. Samples retain
all 14 bits in either representation.

The [ITU-T H.264.1 conformance specification](https://www.itu.int/rec/T-REC-H.264.1-201602-I/en)
describes the original [Professional Profiles vectors](https://www.itu.int/wftp3/av-arch/jvt-site/draft_conformance/Professional_profiles/).
The test set includes the 11 14-bit vectors with jointly coded planes. It
exercises CAVLC Intra, High 4:4:4 Intra and High 4:4:4 Predictive. The 13
vectors with separate colour planes remain unsupported. Three of those also
signal slice groups and transform bypass.

## Output verification

All 1,314 visible source pictures match the native `gbrp14le` frame SHA-256
values from FFmpeg 6.1.1. The comparison reads the complete Annex B inputs and
uses display order. Source timestamps and durations are unknown. The
[per-stream inventory](inventory.jsonl) records the original names, hashes,
format parameters and verified picture counts.

Synthetic 16×16 intra PCM pictures cover both native G/B/R and Y/Cb/Cr
output. Each picture covers the bottom, midpoint and top of the 14-bit sample
range. The same samples also survive AVC stream copy into MP4 and decode with
the regular timestamped video session.

## Paired performance

Three alternating fresh-process pairs per case run on separate performance
cores, logical CPUs 0 and 6 of an Intel Core i5-12450H. Mediana uses .NET 11
Native AOT on Linux x64. FFmpeg uses one decoder thread and one output thread.
Each measured process opens and decodes the input and hashes all output
pictures. The host also ran corpus transfers and independent validation on
other cores. The previous Mediana decoder rejected these inputs.

| Input | Profile | Input bytes | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | --- | ---: | ---: | ---: | ---: |
| `PPCV444I3_2008.bits` | CAVLC 4:4:4 Intra | 32,130,930 | 120 | 9.13 s / 4.94 s / 139.9 MB | 16.43 s / 12.03 s / 94.2 MB |
| `PPH444I3_2008.bits` | High 4:4:4 Intra | 28,168,695 | 120 | 9.74 s / 6.91 s / 114.4 MB | 16.86 s / 16.87 s / 80.0 MB |
| `PPH444P3_2008.bits` | High 4:4:4 Predictive | 86,519,367 | 118 | 11.73 s / 9.09 s / 135.6 MB | 23.87 s / 21.75 s / 255.1 MB |

Mediana uses 30–33% less peak RSS on the two intra cases. On the predictive
sequence it uses 88% more peak RSS. The [reordering diagnostic](reorder/README.md)
isolates the contribution of the display-order queue.

[Process measurements](measurements.jsonl) · [Observed ranges](ranges.csv) ·
[Frame validation](validation.jsonl) · [Input hashes and exact commands](metadata.json)

## Existing 10-bit decoding

The four Panasonic inputs from the earlier Professional Profiles report
were also decoded in three paired processes with `ec1246de` and `34b2fffa`.
Both processes in each pair ran on logical CPUs 6 and 8. All 40 source pictures
match the previous decoder in each repetition.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| `PPH10I2_Panasonic_A.264` | 477 ms / 475 ms / 34.7 MB | 451 ms / 453 ms / 31.3 MB |
| `PPH10I7_Panasonic_A.264` | 1575 ms / 1576 ms / 45.1 MB | 1583 ms / 1584 ms / 45.1 MB |
| `PPH422I2_Panasonic_A.264` | 582 ms / 589 ms / 33.8 MB | 572 ms / 572 ms / 34.5 MB |
| `PPH422I7_Panasonic_A.264` | 1859 ms / 1857 ms / 62.1 MB | 1869 ms / 1866 ms / 62.8 MB |

[Process measurements](regression-measurements.jsonl) · [Frame validation](regression-validation.jsonl) ·
[Run metadata](regression-metadata.json)

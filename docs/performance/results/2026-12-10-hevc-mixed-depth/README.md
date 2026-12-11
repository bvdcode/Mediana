# HEVC with independent luma and chroma precision

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Earlier Range Extensions corpus results](../2026-12-10-hevc-wide/README.md)

Both Sony ITU streams decode all 16 pictures at 1920×1080 with 4:4:4
sampling. One signals 12-bit luma and 8-bit chroma. The other signals
8-bit luma and 12-bit chroma. Their native sample values match HM 18.0
and the published ITU reconstruction digests. Earlier Mediana `136963ab`
and FFmpeg 6.1.1 stopped on the unequal precisions.

Mediana stores 8-bit planes as bytes and 12-bit planes in unsigned words.
The packed output sizes are 132,710,400 and 165,888,000 bytes respectively.
The shared conversion pipeline produces 1920×1080 PNG previews from both
original streams. The CLI probe reports both component precisions.
[Input hashes, reconstruction digests and PNG checks](native-verification.jsonl)

These two results extend the comparison archive to all 49 ITU Range
Extensions inputs. The [previous run](../2026-12-10-hevc-wide/README.md#corpus-coverage)
verified the other 47 inputs with FFmpeg or the published digests and HM.
[ITU-T H.265 §8.6.6](https://www.itu.int/rec/T-REC-H.265)

## Paired complete decode

Three alternating fresh-process pairs use .NET 11 Linux x64 Native AOT
at `bf5b9eca` and HM 18.0 Release with high bit depth enabled, on logical
CPUs 2 and 4 of an Intel Core i5-12450H. Both commands decode to EOF and
write 199,065,600 bytes in display order. The benchmark expands each byte
sample to a native-endian word without changing its numeric value to match
HM's output layout. All bytes match in every pair. Raw Annex B carries no
container timestamps.

| Luma / chroma | HM CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| 12 / 8 bits | 0.870 s / 0.870 s / 714.4 MB | 0.482 s / 0.453 s / 63.0 MB |
| 8 / 12 bits | 0.920 s / 0.921 s / 714.3 MB | 0.444 s / 0.426 s / 73.8 MB |

[HM build and hash](../2026-12-10-hevc-high-throughput/hm-reference.json) ·
[Measurements](measurements.jsonl) · [Validation](validation.jsonl) ·
[Input hashes and commands](metadata.json)

## Previously supported streams

Five alternating fresh-process pairs compare `136963ab` and `bf5b9eca`.
Every native picture hash matches. The two controls are within 1.4% in
median CPU time and 0.2 MB in peak RSS.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| FATE `DSLICE_B_HHI_5.bit`, Main 8 | 1.222 s / 1.221 s / 49.0 MB | 1.206 s / 1.204 s / 49.2 MB |
| FATE `Main_422_10_A_RExt_Sony_1.bin` | 2.430 s / 2.428 s / 84.5 MB | 2.401 s / 2.400 s / 84.5 MB |

[Measurements](control-measurements.jsonl) · [Validation](control-validation.jsonl) ·
[Input hashes and commands](control-metadata.json)

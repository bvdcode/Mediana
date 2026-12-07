# AV1 Professional monochrome and 4:2:0

[AV1 profiles and scalability](../../video-av1-profiles.md) · [AV1 reports](../../reports-av1.md)

## Coverage

The AV1 Professional profile signals twelve-bit precision separately from
the chroma layout. Mediana decodes twelve-bit 4:2:0 and eight-, ten- and
twelve-bit monochrome through the same reconstruction path as Main. Native
twelve-bit samples occupy the low bits of unsigned sixteen-bit words.
[AV1 color configuration, section 5.5.2](https://aomediacodec.github.io/av1-spec/av1-spec.pdf#page=44)

All 108 visible pictures from 19 complete Argon streams match the output
of AOMedia `aomdec` byte for byte and the archive's `md5_ref` digests with film grain
enabled. The selection covers Annex B and low-overhead OBU. It includes
one twelve-bit 4:2:0 stream and 18 monochrome streams at three depths.

[Input hashes, output digests and frame counts](coverage.jsonl)

Fifteen other references reproduce their packaged digests with `aomdec`.
Revision `8355cc62` reports unsupported High profile, 4:2:2, 4:4:4 or RGB on these inputs.
[Sample checks](coverage-boundaries.jsonl) · [Extended color-plane results](../2026-12-06-av1-extended-chroma/README.md)

## Paired decode

Five alternating fresh-process pairs per case use logical CPUs 2 and 4 of an
Intel Core i5-12450H with Ubuntu 24.04 x64. Mediana uses .NET 11 Native AOT at
`8355cc62`. AOMedia `aomdec` 3.8.2 uses one decoder thread. Both decode the
complete original stream and write the same native bytes to temporary memory-backed
files. Output verification takes place after timing. The streams carry no container
timestamps.

| Argon input | Pictures | Output bytes | `aomdec` CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| `test14012`, twelve-bit 4:2:0, Annex B | 1 | 30,016 | 3.50 ms / 3.84 ms / 9.4 MB | 6.51 ms / 6.60 ms / 14.3 MB |
| `test10346`, twelve-bit monochrome, Annex B | 10 | 18,986 | 4.06 ms / 4.43 ms / 10.7 MB | 6.94 ms / 6.94 ms / 14.4 MB |
| `test17204_17367_17136`, twelve-bit monochrome, low-overhead OBU | 24 | 47,900,436 | 0.315 s / 0.315 s / 167.7 MB | 0.984 s / 0.979 s / 70.4 MB |

Values are medians. Elapsed ranges in table order are 3.65–4.10, 4.15–4.56
and 308.25–341.46 ms for `aomdec`, and 6.25–8.49, 6.92–7.06 and
971.11–1,036.94 ms for Mediana. The two smallest outputs complete in under
9 ms including process startup. The 24-picture stream takes 3.10× the elapsed
time at 42.0% of the reference peak RSS.

[Individual measurements](measurements.jsonl) · [Byte comparisons](validation.jsonl) ·
[Input hashes, revisions and commands](metadata.json)

## Existing Main 10 decode

Three alternating fresh-process pairs use the same CPU affinity and a
144-picture 960×540 MP4. They compare .NET 11 Native AOT revisions
`bd1dd514` and `8355cc62`. All 144 native picture hashes and timings match
in every pair. The 0.8% CPU and elapsed changes are within the observed
run ranges.

| Revision | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| `bd1dd514` | 2.841 s | 2.836 s | 41.7 MB |
| `8355cc62` | 2.865 s | 2.857 s | 41.8 MB |

[Individual measurements](regression-measurements.jsonl) ·
[Frame comparisons](regression-validation.jsonl) · [Revisions and commands](regression-metadata.json)

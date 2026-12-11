# Argon AV1 tile-list decoding

[AV1 corpus coverage](../2026-12-10-av1-argon-inventory/README.md) ·
[AV1 workloads](../../video-av1-profiles.md)

Argon 2.1.1 contains 571 large-scale tile streams in six profile groups.
All have Annex B framing. Their reference recipes supply the number of
anchor frames and tile lists. The selected anchor prefix precedes a camera
frame header without tile groups. The following temporal units contain
6,928 tile lists and 83,102 coded tile entries. The largest selection has
128 anchors, and the largest list uses 128 entries. Each tile's anchor index
and coded extent fits its corresponding reference recipe.
[Per-input layout](layout.jsonl)

`Av1TileListDecoder` retains the caller's coded anchors and camera state
and reconstructs the selected tiles into native planar raster output.
Independent tile entries reset motion candidates and decoded-block flags
within their camera tile. A repeated coordinate can therefore carry new
motion without inheriting a block from a preceding entry.
[Decoder contract](../../../../src/Mediana.Codecs.Av1/README.md#large-scale-tile-lists) ·
[AV1 tile-list syntax and decoding process](https://aomediacodec.github.io/av1-spec/#tile-list-obu-syntax)

## Reference reproduction

Build the AOMedia `lightfield_tile_list_decoder` from libaom 3.8.2,
revision `615b5f541e4434aebd993036bc97ebc1a77ebc25`. The generic Release
build uses `AOM_TARGET_CPU=generic`, `CONFIG_AV1_ENCODER=0` and
`CONFIG_LIBYUV=0`. Run the example on the input stream with the anchor and
tile-list counts specified by its packaged reference recipe. The reference
YUV1D output serializes native samples one tile at a time. The runner hashes
that output through a pipe and discards separate anchor-frame dumps.
[Runner usage](../../../../benchmarks/Mediana.MediaComparison/README.md#argon-av1-tile-list-reference) ·
[AOMedia reference example](https://aomedia.googlesource.com/aom/+/refs/tags/v3.8.2/examples/lightfield_tile_list_decoder.c)

## Reference results

| Argon group | Inputs | Matching | Composed tile lists |
| --- | ---: | ---: | ---: |
| `profile0_large_scale_tile` | 140 | 140 | 769 |
| `profile0_large_scale_tile_special` | 54 | 54 | 1,580 |
| `profile1_large_scale_tile` | 136 | 136 | 744 |
| `profile1_large_scale_tile_special` | 54 | 54 | 1,580 |
| `profile2_large_scale_tile` | 139 | 139 | 735 |
| `profile2_large_scale_tile_special` | 48 | 48 | 1,520 |
| Total | 571 | 571 | 6,928 |

All 571 reference outputs match their packaged MD5, totaling 35,666,352,128
native tile bytes. The largest stream is 121,718,216 encoded bytes and
decodes to 4,698,144,768 native bytes. The run leaves the scratch directory empty.
[Per-input reference results](reference-checkpoint.jsonl) · [Run settings](reference-checkpoint.metadata.json)

## Mediana conformance

Linux x64 .NET 11 Native AOT reaches EOF on all 571 original inputs.
Every stream matches the reference and packaged digest, including the
number of composed pictures and the complete YUV1D byte count. The runner
retains one compressed input at a time and hashes the decoded samples
without saving raster output. A generated regression exercises two
tile lists with repeatedly used camera tile coordinates.
[Per-input Mediana verification](mediana-checkpoint.jsonl) · [Run settings](mediana-checkpoint.metadata.json) ·
[Regression test](../../../../tests/Mediana.Codecs.Av1.Tests/Av1TileListTests.cs)

## Paired complete decode

Both implementations read the original Annex B stream and produce YUV1D.
Timed processes write one regular output file at a time. SHA-256, packaged
YUV1D MD5 and output extent agree in every pair and are verified outside
timing. Separate anchor
dumps from the libaom example also go to `/dev/null`. Three alternating
fresh-process pairs per input use logical CPU 6 of an Intel Core i5-12450H.
Mediana uses Linux x64 .NET 11 Native AOT and pooled buffers. The comparison
links the same official example to Ubuntu's optimized libaom 3.8.2 build.
The six smallest inputs include process startup. Values are medians.

| Input | Composed frames | Encoded bytes | Decoded bytes | libaom CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: | ---: |
| Main `test12015` | 5 | 1,761 | 30,720 | 3.8 ms / 4.2 ms / 8.5 MB | 6.9 ms / 60.8 ms / 13.6 MB |
| Main Special `test17` | 10 | 3,522 | 552,960 | 5.2 ms / 7.1 ms / 9.2 MB | 10.4 ms / 10.8 ms / 13.8 MB |
| High `test8366` | 1 | 1,104 | 49,152 | 3.9 ms / 4.2 ms / 8.5 MB | 6.8 ms / 7.2 ms / 13.8 MB |
| High Special `test1` | 10 | 3,911 | 258,048 | 4.6 ms / 5.0 ms / 8.9 MB | 9.7 ms / 10.2 ms / 13.8 MB |
| Professional `test16825` | 1 | 2,957 | 196,608 | 5.5 ms / 5.9 ms / 12.1 MB | 9.4 ms / 9.8 ms / 14.8 MB |
| Professional Special `test1` | 10 | 10,162 | 196,608 | 8.0 ms / 8.8 ms / 9.0 MB | 10.6 ms / 11.1 ms / 13.8 MB |
| Main Special `test34` | 50 | 2,305,483 | 163,184,640 | 0.668 s / 0.669 s / 239.4 MB | 2.302 s / 2.326 s / 120.6 MB |
| High Special `test32` | 50 | 3,609,606 | 163,184,640 | 1.483 s / 1.484 s / 858.4 MB | 3.717 s / 7.577 s / 346.9 MB |
| Professional Special `test23` | 10 | 1,406,943 | 121,651,200 | 0.694 s / 0.694 s / 428.7 MB | 1.909 s / 1.910 s / 215.7 MB |

On the three sustained inputs, Mediana uses 2.51–3.44× the reference CPU
and 40–50% of its peak RSS. This includes decoding all anchors and composing
all requested pictures. On High Special `test32`, elapsed time for Mediana
ranges from 3.81 to 7.60 s on the shared host. CPU time ranges from 3.67 to
3.79 s.
[Measured runs](measurements.jsonl) · [Output validation](validation.jsonl) ·
[Build and CPU settings](measurements.metadata.json)

## CPU samples

Three separate runs per sustained input write YUV1D to `/dev/null`.
Process CPU sampling uses a nominal 2,503 µs interval on the same logical
CPU. The listed counts group leaf symbols from the shared AV1 decoder.

| Input | Warped motion | Subpixel convolution | Motion compensation | All samples |
| --- | ---: | ---: | ---: | ---: |
| Main Special `test34` | 54 | 598 | 291 | 2,670 |
| High Special `test32` | 502 | 638 | 288 | 4,297 |
| Professional Special `test23` | 448 | 409 | 152 | 2,285 |

[Per-symbol profiles](profile.json)

[Subsequent warped motion optimization and paired measurements](../2026-12-10-av1-warp-prediction/README.md)

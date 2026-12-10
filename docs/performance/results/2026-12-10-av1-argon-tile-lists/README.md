# Argon AV1 tile-list reference coverage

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

The AV1 tile-list process uses externally supplied anchor frames and the
camera frame state to decode each coded tile and compose the requested
output. All six smallest streams stop in Mediana's ordinary AV1 decoder
on the camera header's incomplete frame. The tile-list decode workload
is tracked separately from ordinary AV1, with Mediana CPU and memory
results pending a decoder for that process.
[Mediana probes](../2026-12-10-av1-argon-inventory/large-scale-tile-probes.jsonl) ·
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

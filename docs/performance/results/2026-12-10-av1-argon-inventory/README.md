# Argon AV1 corpus coverage

[AV1 reports](../../reports-av1.md) · [Earlier Argon coverage](../2026-12-09-av1-argon-core/README.md)

## Complete Core groups

Mediana reached EOF on all 2,389 original Core streams. All 26,759 shown
pictures match the packaged native YUV MD5s. These runs use decoder
revision `43b3173c` and the same shown-layer selection as the low-overhead
checks. The previous build reached EOF on the same inputs. It matched
2,379 streams and 26,641 pictures. The ten corrected streams also match
`aomdec` 3.8.2. [Picture-edge correction](../2026-12-10-av1-cfl-frame-edge/README.md)

| Annex B group | Inputs | Matching pictures | Repaired inputs |
| --- | ---: | ---: | ---: |
| `profile0_core` | 764 | 8,681 | 2 |
| `profile1_core` | 731 | 8,424 | 1 |
| `profile2_core` | 894 | 9,654 | 7 |
| Total | 2,389 | 26,759 | 10 |

[Core checks](core.jsonl) · [Run metadata](core.metadata.json)

## Complete Special groups

All 330 Core Special and low-overhead Special streams reached EOF on
decoder revision `43b3173c`. The complete native output matches Argon's
packaged digest on every input, covering 2,671 shown pictures.

| Profile | Core Special inputs / matching pictures | Low-overhead Special inputs / matching pictures |
| --- | ---: | ---: |
| Main | 55 / 441 | 55 / 464 |
| High | 55 / 442 | 55 / 444 |
| Professional | 55 / 432 | 55 / 448 |
| Total | 165 / 1,315 | 165 / 1,356 |

[Special checks](special.jsonl) · [Run metadata](special.metadata.json)

## Low-overhead and profile switching

The complete low-overhead groups and the profile-switching group pass on
the original Argon 2.1.1 streams. Mediana and AOMedia `aomdec` 3.8.2 reached
the end of every stream, emitted the same number of shown pictures and
matched the packaged native YUV MD5 on every input.

| Archive group | Framing | Inputs | Matching pictures |
| --- | --- | ---: | ---: |
| `profile0_not_annexb` | Low-overhead OBU | 15 | 110 |
| `profile1_not_annexb` | Low-overhead OBU | 14 | 113 |
| `profile2_not_annexb` | Low-overhead OBU | 8 | 82 |
| `profile_switching` | Annex B | 7 | 76 |
| Total | | 44 | 381 |

These runs use Linux x64 .NET 11 Native AOT at decoder revision `c1b4f570`.
Mediana selects operating point zero and emits every shown spatial layer.
`aomdec` uses one thread and `--all-layers`. A single MD5 covers all visible
sample bytes in display order. Three comparison controls cover low-overhead
and Annex B framing and confirm that the digest equals the MD5 of the
existing native YUV output. The three per-picture SHA-256 outputs also
match the earlier benchmark executable byte for byte.

The [Argon archive](https://aomedia.org/av1-video-decoder-verification-tool/)
has SHA-256
`33ff3d2ca3c53706c00a49c7c752dcedf431a8e771d369a45351c15198a4c242`.
Reproduce the runs with [the corpus runner](../../../../benchmarks/Mediana.MediaComparison/README.md)
using the groups in the table and `--reference all`.

[Low-overhead checks](low-overhead.jsonl) · [Run metadata](low-overhead.metadata.json) ·
[Profile-switching checks](switching.jsonl) · [Run metadata](switching.metadata.json)

## Stress pilot

The three Stress groups contain 252 inputs. The pilot selects the smallest
input, the first quartile and the median-sized input by encoded bytes from
each profile. On a single efficiency core with a 180-second limit per
decoder, Mediana `e3cf3592` completes five of the nine inputs. Their
270 shown pictures match Argon. AOMedia `aomdec` 3.8.2 completes the four
inputs that reached the Mediana limit and matches their packaged digests.

Repeats on a performance core with Mediana `a50b5c52` complete
`test21383` and `test82775`. All 40 shown pictures in each input match
Argon. The repeats change both CPU type and decoder revision.

Mediana `2b810fe3` completes the other two inputs on logical CPU 6
with a 650-second budget per stream. The 40 shown pictures of
`test63365` and the 120 shown pictures of `test57539` match their packaged
digests. All nine pilot inputs now have a complete native output check.

[Stress pilot checks](stress-pilot.jsonl) · [Run metadata](stress-pilot.metadata.json) ·
[`test21383` repeat](stress-test21383.jsonl) · [Run metadata](stress-test21383.metadata.json) ·
[`test82775` repeat](stress-test82775-check.json) ·
[`test63365` and `test57539` repeats](stress-retry.jsonl) · [Run metadata](stress-retry.metadata.json)

The next three smallest unchecked inputs from each profile add nine
complete streams and 250 matching pictures. Mediana `250eaaac` runs up to
three independent processes on logical CPUs 8, 10 and 11, with a 510-second
budget per stream. Across both selections, 18 of the 252 Stress inputs have
complete native output checks against the packaged digests.
[Additional Stress checks](stress-next.jsonl) · [Run metadata](stress-next.metadata.json)

The next ten smallest unchecked inputs in each profile all reach EOF on
Mediana `1c49a47f`. All 1,620 shown pictures match their packaged digests.
Two independent processes share logical CPUs 8 and 10 with a 600-second
budget per stream. The three selections cover 48 of 252 Stress inputs.

| Group | Inputs | Matching pictures |
| --- | ---: | ---: |
| `profile0_stress` | 10 | 550 |
| `profile1_stress` | 10 | 560 |
| `profile2_stress` | 10 | 510 |

[Stress checks](stress-followup.jsonl) · [Run metadata](stress-followup.metadata.json)

### Paired 8K decode

Three alternating fresh-process pairs decode all 40 pictures from
`test82775` at 8192×4352 with 8-bit 4:4:4 sampling. Both programs use
logical CPU 6 on an Intel Core i5-12450H. Mediana `a50b5c52` uses Linux
x64 .NET 11 Native AOT and the `video-corpus-yuv-md5` operation.
AOMedia `aomdec` 3.8.2 uses one thread, all layers and its native YUV
MD5 output. Each of the six runs matches the Argon digest.

| Engine | Median CPU | Median elapsed | Median peak RSS |
| --- | ---: | ---: | ---: |
| AOMedia aomdec | 75.828 s | 75.829 s | 1022.5 MB |
| Mediana | 228.674 s | 229.723 s | 606.1 MB |

[Measurements](measurements.jsonl) · [Validation](validation.jsonl) · [Input and expected digest](stress-test82775-check.json)

## Coded-row decoder Stress checkpoint

The later selection covers the 204 outstanding Stress inputs with Mediana
`acc71d6f`. Mediana reached EOF and matched the packaged digests on
7,970 shown pictures across 135 inputs. With the separate retry and the
earlier selections, this verifies 184 of the 252 inputs. Two independent processes
use logical CPUs 8 and 10 with a 600-second limit per stream.

| Group | Inputs | Matching pictures |
| --- | ---: | ---: |
| `profile0_stress` | 59 | 3,560 |
| `profile1_stress` | 36 | 2,170 |
| `profile2_stress` | 40 | 2,240 |

The High-profile input `test8848.obu`, SHA-256
`34257dcbaacc393aecc8bffbae98f37a1d763c3538b65a6e47aaa61613da76a9`,
reached the 600-second limit. AOMedia `aomdec` 3.8.2 finishes all 40 pictures
in 26.9 seconds on logical CPU 11 and returns the packaged digest
`2aa756146f997c729df3236a6c5c7502`. Both decoders also finish on a separate
retry on logical CPU 3 with a 1,200-second limit and match the published
digest. This retry uses a different core type and timeout.
[Retry result](stress-test8848-check.jsonl) · [Run metadata](stress-test8848-check.metadata.json)

[Per-input checks](stress-coded-rows-checkpoint.jsonl) · [Selection metadata](stress-coded-rows-selection.metadata.json)

## Large-scale tiles

The archive contains 415 large-scale tile inputs and 156 large-scale tile
Special inputs. The packaged commands supply an anchor-frame count and a
tile-list count to AOMedia's light-field decoder. The normal Mediana AV1
decode path stopped at the first incomplete tile grid on the smallest
input of each of the six groups. These flows require the camera-frame
header, anchor references and tile-list output placement.
[Tile-list layout and reference verification](../2026-12-10-av1-argon-tile-lists/README.md) ·
[Probe results](large-scale-tile-probes.jsonl) ·
[AV1 tile list syntax](https://aomediacodec.github.io/av1-spec/#tile-list-obu-syntax) ·
[AOMedia tile-list example](https://aomedia.googlesource.com/aom/+/refs/tags/v3.8.2/examples/lightfield_tile_list_decoder.c)

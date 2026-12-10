# AV1 Argon Core and profile switching

[AV1 reports](../../reports-av1.md) · [Annex B container mapping](../../../av1-container-mapping.md)

## Selection

Argon 2.1.1 contains distinct Core, Core Special, low-overhead Special and
profile-switching groups. The selection takes 32 files from each of the three
Core groups, four from each Core Special and low-overhead Special group, and all
seven profile-switching files. Each group is sorted by encoded file size and
archive member name. For a group of size `N` and sample count `K`, selected
one-based ranks are `floor(i × N / K)` for `i` from 1 through `K`.

## Annex B boundaries

An Annex B temporal delimiter belongs at the start of the first frame unit.
In compatible mode Mediana splits a declared temporal unit at an additional
delimiter when it starts a frame unit and is followed by a sequence header.
The warning describes the split. Each resulting packet retains its encoded
OBUs and has no inferred timestamp. Strict mode rejects the placement.
[AV1 Annex B framing](https://aomediacodec.github.io/av1-spec/#length-delimited-bitstream-semantics)

.NET 11 Native AOT at `841611c6` decoded all 127 inputs. All 1,279
visible pictures match `aomdec` 3.8.2 byte for byte with film grain enabled,
and both decoders match the corresponding packaged Argon digests. The
previous build, `41887efd`, matched 106 inputs and 1,055 pictures. The other
21 inputs stopped at additional temporal delimiters. The compatible reader
recovered 25 temporal units across those 21 files.

| Argon group | Inputs | Matching pictures | Inputs recovered |
| --- | ---: | ---: | ---: |
| Core | 96 | 1,023 | 18 |
| Core Special | 12 | 86 | 2 |
| Low-overhead Special | 12 | 94 | 0 |
| Profile switching | 7 | 76 | 1 |

The seven profile-switching streams exercise all six ordered transitions
among Main, High and Professional. `profile1_core/streams/test1251.obu` from
the earlier extended-profile selection also yields eight matching pictures
in compatible mode. Its native output MD5 is `9b16dfd38ceb77a2e30ac2c0617f47a5`.

[Input hashes, baseline and compatible-mode output checks](coverage.jsonl)

## Paired decode

Three alternating fresh-process pairs use logical CPUs 2 and 4 on an Intel
Core i5-12450H with Ubuntu 24.04 x64. Mediana runs as .NET 11 Native AOT at
`841611c6`. AOMedia `aomdec` 3.8.2 uses one decoder thread and writes all
layers. Both decode from start to end and write native samples to temporary
files on NVMe. Output validation follows timing. Every byte matches in all
pairs. The inputs have no container timestamps.

| Argon stream | Pictures | Output bytes | `aomdec` CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| `test10684_10584`, Main with changing geometry | 15 | 216,228,932 | 5.917 s / 5.920 s / 805.7 MB | 23.377 s / 23.376 s / 296.2 MB |
| `test7513`, High 4:4:4 opening at 3991×3659 | 6 | 303,986,490 | 9.093 s / 9.138 s / 942.4 MB | 21.093 s / 21.055 s / 454.3 MB |
| `test15823`, Professional 10-bit monochrome opening at 16384×2176 | 9 | 641,728,512 | 6.662 s / 6.662 s / 1036.6 MB | 11.402 s / 11.591 s / 555.1 MB |
| `test7820_4781`, Main to High | 16 | 467,938 | 8.2 ms / 8.5 ms / 13.0 MB | 36.1 ms / 36.0 ms / 14.9 MB |

Values are medians. The three larger outputs take 1.74–3.95× the elapsed
time at 37–54% of the reference peak RSS.

[Individual measurements](measurements.jsonl) · [Metric ranges](ranges.csv) ·
[Byte comparisons](validation.jsonl) · [Input hashes and commands](metadata.json)

## Valid Annex B before and after

Three fresh-process pairs compare `41887efd` with `841611c6` on the valid
nine-picture Argon High stream `test7113`, with the same CPU affinity.
All 49,141,272 native output bytes match. Elapsed medians differ by less
than 1 ms in this workload.

| Revision | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| `41887efd` | 0.948 s | 0.942 s | 79.8 MB |
| `841611c6` | 0.964 s | 0.942 s | 74.4 MB |

[Individual measurements](regression-measurements.jsonl) · [Metric ranges](regression-ranges.csv) ·
[Byte comparisons](regression-validation.jsonl) · [Commands and revisions](regression-metadata.json)

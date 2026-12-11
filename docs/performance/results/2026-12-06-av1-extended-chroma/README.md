# AV1 High and Professional color planes on Argon

[AV1 profiles and scalability](../../video-av1-profiles.md) · [AV1 reports](../../reports-av1.md)

## Coverage

High uses full-resolution color planes at eight and ten bits. Professional
also supports horizontally subsampled 4:2:2 and twelve-bit 4:4:4. Identity-matrix
streams expose G, B and R in their original plane order. Prediction, the frame
filters and film-grain synthesis use independent horizontal and vertical sampling.
[AV1 color configuration](https://aomediacodec.github.io/av1-spec/#color-config-syntax)

The selection from Argon 2.1.1 includes all 22 low-overhead OBU streams in the
High and Professional groups and the smallest 25 Annex B items from each core
group. The .NET 11 Native AOT build matches `aomdec` byte for byte and the
packaged digests on 450 visible pictures in 71 streams. Film grain changes
the packaged digest for 29 of the matching streams. Three multi-picture
streams that previously stopped at the inverse ADST4 range check now match
the packaged output. The ADST4 range applies to the fixed-point accumulator
before rounding.
[Inverse ADST4](https://aomediacodec.github.io/av1-spec/#inverse-adst4-process)

`profile1_core/streams/test1251.obu` places a second temporal delimiter in
the first temporal unit's third frame unit. `aomdec` decodes it and matches
the packaged digest. The Mediana Annex B reader at `41887efd` reports invalid
placement. The compatible mode introduced in `841611c6` recovers the sequence
boundary and produces the same digest. [AV1 Annex B framing](https://aomediacodec.github.io/av1-spec/#length-delimited-bitstream-semantics) ·
[Compatible-mode coverage](../2026-12-09-av1-argon-core/README.md)

[Argon member names, input hashes and output checks](coverage.jsonl)

## Indexed containers

The six-picture `professional422.obu` and `high444.obu` fixtures are remuxed
with FFmpeg 6.1.1 using `-r 12 -f obu -i <input> -c:v copy <output>`. Mediana
and FFmpeg with `libdav1d` match all six frame hashes in each MP4 and MKV.
MP4 frame times and durations match exactly. In MKV, Mediana reconstructs the
declared 83,333,333 ns frame cadence, while FFmpeg reports millisecond packet
times and 83 ms durations. The largest absolute difference in frame start times
in these six-picture files is 0.334 ms.

[Container input hashes and comparisons](containers.jsonl)

## Paired decode

Five alternating fresh-process pairs use logical CPUs 2 and 4 of an Intel
Core i5-12450H with Ubuntu 24.04 x64. Mediana uses .NET 11 Native AOT at
`41887efd`. AOMedia `aomdec` 3.8.2 uses one decoder thread. Both decode the
complete inputs and write native output to temporary memory-backed files.
Validation follows timing. All output bytes match. The inputs are elementary
streams without container timestamps.

| Argon stream | Pictures | Output bytes | `aomdec` CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| `test8666`, High 10-bit 4:4:4 | 6 | 474,048 | 28.1 ms / 28.4 ms / 62.6 MB | 22.6 ms / 23.5 ms / 15.3 MB |
| `test8833`, High 10-bit planar RGB | 4 | 128,457,504 | 0.994 s / 1.019 s / 788.5 MB | 3.496 s / 3.489 s / 203.8 MB |
| `test17362`, Professional 12-bit 4:2:2 | 3 | 39,713,974 | 0.359 s / 0.368 s / 196.5 MB | 0.852 s / 0.850 s / 93.3 MB |
| `test17143`, Professional 12-bit 4:4:4 | 9 | 1,388,064 | 46.5 ms / 46.9 ms / 87.3 MB | 39.4 ms / 39.0 ms / 16.9 MB |

Values are medians. On the two larger outputs, elapsed time is 3.42× and
2.31× the reference and peak RSS is 25.8% and 47.5% of the reference,
respectively. On the two smaller outputs, elapsed time is about 17% lower.

[Individual measurements](measurements.jsonl) · [Metric ranges](ranges.csv) ·
[Byte comparisons](validation.jsonl) · [Input hashes and commands](metadata.json)

## Existing Main 10 decode

Three fresh-process pairs compare the earlier `8355cc62` build and `41887efd`
on a 960×540 4:2:0 MP4 using the same CPU affinity. All 144 picture hashes,
presentation times and durations match in every pair. The 2.1% higher CPU and
elapsed medians fall within the overlapping run ranges. Peak RSS has the same
median in both builds.

| Revision | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| `8355cc62` | 3.366 s | 3.361 s | 41.8 MB |
| `41887efd` | 3.436 s | 3.432 s | 41.8 MB |

[Individual measurements](regression-measurements.jsonl) ·
[Frame comparisons](regression-validation.jsonl) · [Commands and revisions](regression-metadata.json)

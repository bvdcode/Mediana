# AV1 low-overhead OBU reading and decoding

[AV1 packet framing](../../containers.md) · [AV1 decode comparisons](../../video-av1.md) ·
[AV1 Annex B results](../2026-12-06-av1-annexb/README.md)

`Av1ObuReaderFactory` reads a forward-only stream of explicitly sized AV1
OBUs and returns one packet per temporal unit. It preserves the original
encoding of lengths and extension headers. Elementary packets have no
container timestamps or durations. [AV1 specification, sections 5.2 and 7.5](https://aomediacodec.github.io/av1-spec/)

## Argon coverage

All 15 original files in `profile0_not_annexb` from
[Argon 2.1.1](https://aomedia.org/av1-video-decoder-verification-tool/) read to
EOF. The concatenated packet output from the 119 temporal units matches
each original file hash. The decoder matches the packaged native YUV MD5
on all 65 pictures from 10 streams. Two streams exercise redundant frame
headers. Three exceed the decoder's base-layer operating-point or scalability
support.

`test12293_12304.obu` changes from 10-bit monochrome to 8-bit 4:2:0. Mediana
matches the packaged MD5. The FFmpeg rawvideo command selects a single pixel
format, which can produce a different digest on such streams. The inventory
records each output independently.

[Input hashes, packet counts, decoder outcomes and YUV digests](argon-verification.jsonl)

[Follow-up results with redundant frame headers](../2026-12-06-av1-redundant-header/README.md)

## Paired performance

The input is the byte-identical low-overhead OBU representation of the UVG
Bosphorus stream documented in the [Annex B comparison](../2026-12-06-av1-annexb/README.md).
Each fresh process reads the complete input. The read operation emits the
original sized OBU stream. The decode operation hashes 120 native 1080p
frames. Paired runs use .NET 11 Native AOT and FFmpeg 6.1.1 on logical CPUs
2 and 4 of an Intel Core i5-12450H. FFmpeg decodes with libdav1d on one decoder
thread and writes frame hashes with one output thread.

| Operation | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| Bosphorus OBU read | 0.045 s / 0.044 s / 55.3 MB | 0.008 s / 0.007 s / 14.5 MB |
| Bosphorus OBU decode | 1.720 s / 1.065 s / 113.6 MB | 11.558 s / 11.556 s / 68.2 MB |

All 1,423,333 OBU bytes and all 120 native frame hashes match in each of
three pairs. [Measurements](measurements.jsonl) · [Ranges](ranges.csv) ·
[Output checks](validation.jsonl) · [Exact commands and input hashes](metadata.json)

## Annex B reader regression

The Annex B reader shares staging and resource ownership with the new OBU
reader. Five alternating pairs read the complete Bosphorus Annex B input
on CPUs 2 and 4. All normalized OBU output bytes match.

| Earlier Annex B reader CPU / elapsed / peak RSS | Shared reader CPU / elapsed / peak RSS |
| ---: | ---: |
| 7.64 ms / 6.26 ms / 13.2 MB | 7.74 ms / 6.30 ms / 13.2 MB |

[Measurements](annexb-regression-measurements.jsonl) · [Output checks](annexb-regression-validation.jsonl) · [Exact commands](annexb-regression-metadata.json)

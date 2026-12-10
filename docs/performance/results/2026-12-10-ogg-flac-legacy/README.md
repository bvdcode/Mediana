# Historical FLAC in Ogg

[Container comparisons](../../containers.md) · [Ogg reading](../../../ogg-reading.md) ·
[Standard mapping 1.0](../2026-12-10-ogg-flac/README.md)

The historical mapping identifies its logical stream with an unversioned
`fLaC` packet. Separate native metadata packets supply STREAMINFO and
Vorbis comments. The last metadata packet can share its completion page
with audio. The reader indexes audio frames and their granules in the
same timeline as mapping 1.0. Compatible mode reports the historical mapping
once per logical stream. These inputs retain CRC, sequence, packet and
end-of-stream checks. [Xiph mapping history](https://xiph.org/flac/ogg_mapping.html) ·
[FFmpeg 6.1.1 mapping implementation](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavformat/oggparseflac.c)

| Original archive file | Bytes | SHA-256 |
| --- | ---: | --- |
| [Yesterday.ogg](https://samples.ffmpeg.org/flac/Yesterday.ogg) | 11,333,652 | `3efb25d3693b0d3fd28b6ad1323ed78904a84f1f329b12c62079e622a1c880db` |
| [When I Grow Up.ogg](https://samples.ffmpeg.org/flac/When%20I%20Grow%20Up.ogg) | 24,087,101 | `16145b8a83496bca393bc88674de0447a50c9700d983e3bf67721011c0d95bd5` |
| [Mapping 1.0 control](https://samples.ffmpeg.org/flac/01_-_dungeon.ogg) | 6,197,323 | `be67d426aa7f4f5e44788527a5e1a013fd91a03c57ed1509b384f6eee96cabba` |

The archive originals decode without repackaging. The full output of both
legacy tracks agrees byte for byte with FFmpeg. The library agrees with
the FFmpeg demuxer on all 3,179 compressed packet hashes and its 3,153
explicit PTS values. Every indexed clock and packet duration also agrees
with the corresponding decoded frame reported by FFmpeg. Twelve seeks
include the first, middle and final frame, backward requests and requests
within frames. The selected timestamps and PCM hashes agree with the
same full decode. [Packet and seek checks](packet-and-seek-verification.json)

## Complete decode measurements

Seven fresh-process pairs alternate order on logical CPUs 2 and 4 of an
Intel Core i5-12450H. Mediana `f7952485` uses Linux x64 .NET 11 Native AOT.
FFmpeg 6.1.1 uses its native FLAC decoder. Each process demuxes the original
file, decodes every complete frame and writes interleaved S32LE. The table
lists medians as CPU ms / elapsed ms / peak RSS MB.

| Input | FFmpeg | Mediana | Samples per channel |
| --- | ---: | ---: | ---: |
| Yesterday, 126.6 s | 164.4 / 148.0 / 56.4 | 323.2 / 247.3 / 21.4 | 5,583,744 |
| When I Grow Up, 205.5 s | 265.1 / 233.1 / 56.5 | 554.8 / 451.6 / 22.3 | 9,062,784 |
| Mapping 1.0 control, 84.6 s | 118.7 / 107.9 / 55.9 | 210.7 / 164.4 / 21.4 | 3,730,860 |

Every pair produces identical PCM. The legacy outputs are 44,669,952 and
72,502,272 bytes, respectively. Mediana uses 1.97× and 2.09× the reference CPU
time and 38% and 39% of its peak RSS.
[Measurements](final-measurements.jsonl) · [Validation](final-validation.jsonl) ·
[Commands and fingerprints](final-metadata.json)

## Ogg page checksums

In six profiling runs of the 205.5-second legacy track, page checksums
account for 302 of 1,636 native leaf samples. The checksum now consumes
eight bytes at a time using eight lookup tables and retains the Ogg
polynomial, the zeroed checksum field and checksum verification.
[Before profile](legacy-profile.json)

Seven additional pairs compare `1f108f5a` and `f7952485` with identical
settings and output hashes. All 48 Ogg reader tests pass.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| Yesterday | 361.2 ms / 285.3 ms / 21.8 MB | 328.8 ms / 248.6 ms / 21.6 MB | −9.0% |
| When I Grow Up | 635.6 ms / 525.5 ms / 22.3 MB | 535.6 ms / 456.9 ms / 22.3 MB | −15.7% |
| Mapping 1.0 control | 251.6 ms / 184.8 ms / 21.4 MB | 207.4 ms / 167.0 ms / 21.5 MB | −17.6% |

[Paired measurements](crc-measurements.jsonl) · [Validation](crc-validation.jsonl) ·
[Commands and fingerprints](crc-metadata.json)

## Truncated sample

[The libFLAC 1.0.4 fixture](https://samples.ffmpeg.org/ogg/flac-in-ogg/old_flac_in_ogg_flac_1_0_4.ogg)
ends inside Ogg page 1,757, with 3,117 of its 4,187 declared payload bytes.
Its initial STREAMINFO declares 10,581,167 samples per channel. The 649
complete audio packets cover 2,990,592 samples per channel, which FFmpeg
outputs as a partial stream. In compatible mode Mediana reports the incomplete
page. Strict mode rejects the unversioned identification.
[Page extent and partial PCM fingerprint](truncated-input.json)

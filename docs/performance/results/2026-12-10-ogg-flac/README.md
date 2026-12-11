# FLAC in Ogg corpus comparison

[Ogg reading](../../../ogg-reading.md) · [Audio comparisons](../../audio.md) ·
[RFC 9639 §10.1](https://www.rfc-editor.org/rfc/rfc9639.html#section-10.1)

## Original chained input

The unmodified [FATE chained input](https://fate-suite.ffmpeg.org/ogg-flac/chained-meta.ogg)
contains two FLAC links. Mediana opens it as two selectable streams and reports
the original titles, “First Stream” and “Second Stream”. Each link has two
encoded frames, 8,820 mono samples at 44.1 kHz and a 0.2-second duration. The
decoded S32LE bytes match FFmpeg on both links. The reference decodes each exact
logical-stream byte range separately because its raw muxer encounters the reset
of packet timestamps when processing the concatenation. Mediana receives the
original file for both selections. [Per-link fingerprints](chained-reference.json)

The Ogg tests exercise known and unspecified metadata packet counts, independent
links, a nonzero granule origin on a single audio page, final granule validation,
and forward and backward seek through the public audio session.

## Whole-file workloads

Both engines demux the complete input and write interleaved signed 32-bit
little-endian PCM. The sources exercise 16-bit and 24-bit coding at 44.1, 48
and 192 kHz. The music track keeps its original Ogg framing. The two 24-bit
sources retain their original FLAC frames in newly muxed Ogg pages. The
FFmpeg Samples and FATE source fingerprints are:

| Source | Original SHA-256 |
| --- | --- |
| [Music track](https://samples.ffmpeg.org/flac/01_-_dungeon.ogg) | `be67d426aa7f4f5e44788527a5e1a013fd91a03c57ed1509b384f6eee96cabba` |
| [192 kHz FLAC](https://samples.ffmpeg.org/flac/24-bit_192kHz.flac) | `62820871f714129e7ed4732c6debf642d55964bb6bee98db6ad21e69be9d1281` |
| [FATE 24-bit FLAC](https://fate-suite.ffmpeg.org/filter/seq-3341-7_seq-3342-5-24bit.flac) | `6d0cb242cad1cc7076b1a9b56e139506c4c86880b000edbaa899b5ac08564210` |

The remux command is the same for both 24-bit sources. The runner metadata
contains the derived SHA-256 and exact arguments. Each measurement records
the output fingerprint.

```sh
ffmpeg -nostdin -v error -xerror -i INPUT.flac -map 0:a:0 -map_metadata -1 \
  -c:a copy -fflags +bitexact OUTPUT.ogg
```

Five alternating fresh-process pairs per build run on logical CPUs 2 and 4
of an Intel Core i5-12450H. Mediana uses Linux x64 .NET 11 Native AOT, and
FFmpeg 6.1.1 uses its native FLAC decoder. The measurements include
demuxing, decoding and writing the complete PCM stream. Decimal MB are
used for peak process RSS. The output bytes agree across every process.

## Frame CRC

A CPU-time sampling profile of eight full music-track decodes in revision
`55f573e4` placed 916 of 2,140 leaf samples (42.8%) in the bitwise frame
CRC routine. The table-driven version uses the same polynomial, byte order
and initial remainder. FLAC and AC-3 share the table previously used in AC-3.
ADTS reuses the table for byte-aligned regions with its own initial remainder.
The FLAC path checks cancellation every 1,024 bytes.

## Decode measurements

Medians show CPU ms / elapsed ms / peak RSS MB. The change column compares
Mediana CPU with and without the CRC table.

| Workload | FFmpeg | Mediana `55f573e4` | Mediana `0eccbc09` | CPU change |
| --- | ---: | ---: | ---: | ---: |
| Original 16-bit music | 117.8 / 107.7 / 55.5 | 467.5 / 412.5 / 21.4 | 269.6 / 225.4 / 21.4 | -42.3% |
| 192 kHz 24-bit stereo | 56.2 / 52.2 / 55.4 | 171.4 / 155.7 / 14.3 | 81.5 / 68.2 / 14.0 | -52.4% |
| FATE 48 kHz 24-bit stereo | 68.4 / 61.4 / 55.4 | 252.3 / 233.8 / 14.5 | 120.0 / 101.3 / 14.4 | -52.5% |

| Workload | Samples per channel | Output bytes | Output SHA-256 |
| --- | ---: | ---: | --- |
| Original 16-bit music | 3,730,860 | 29,846,880 | `5930e01639aca288212638c8bbae540f8ef89eb8dd3c7a40e94dd3a6a6509be3` |
| 192 kHz 24-bit stereo | 883,968 | 7,071,744 | `2c20de3de9f1761e7a877e181d77ca331d96ee4d68143ba6318d0c0b2605c84e` |
| FATE 48 kHz 24-bit stereo | 1,343,998 | 10,751,984 | `bda3de994bec845a2a6e432250b4840d120b36d1f246925509a5a20faf27c108` |

[Profile](baseline-profile.json) ·
[Before measurements](before-crc-measurements.jsonl) ·
[Before validation](before-crc-validation.jsonl) ·
[Before commands](before-crc-metadata.json) ·
[After measurements](after-crc-measurements.jsonl) ·
[After validation](after-crc-validation.jsonl) ·
[After commands](after-crc-metadata.json)

## Encode reference

The source is the full S32LE PCM decoded from the original music track. The
FFmpeg reference uses 16-bit FLAC at compression level 5 and the same CPUs as
the decode comparison. Its five outputs are byte-identical and independently
decode to exactly the source S32LE bytes. The [paired encoding report](../2026-12-10-flac-ogg-encode/README.md)
compares both encoders on the complete Dungeon track and a 24-bit FATE input.

```sh
ffmpeg -nostdin -v error -xerror -i 01_-_dungeon.ogg -map 0:0 \
  -c:a pcm_s32le -f s32le source.s32le
ffmpeg -nostdin -v error -xerror -f s32le -ar 44100 -ac 2 -i source.s32le \
  -map 0:0 -threads 2 -c:a flac -sample_fmt s16 -compression_level 5 \
  -fflags +bitexact -f ogg reference.ogg
```

FFmpeg median CPU ms / elapsed ms / RSS MB is 187.1 / 182.2 / 58.1.
The output is 5,579,660 bytes. [Encode runs](encode-reference.jsonl)

## Historical mapping

[The libFLAC 1.0.4 sample](https://samples.ffmpeg.org/ogg/flac-in-ogg/old_flac_in_ogg_flac_1_0_4.ogg)
uses the unversioned mapping documented as historical by
[Xiph](https://xiph.org/flac/ogg_mapping.html). FFmpeg decodes its 2,990,592
samples per channel at 44.1 kHz to S32LE SHA-256
`f2824cc183d6dad71303a3c285d0a9cb7f15f8f1a894515c0c4eb513d6ad1141`.
The reader in `0eccbc09` accepts the standardized version 1.0 mapping.
[Historical Ogg FLAC coverage](../2026-12-10-ogg-flac-legacy/README.md)

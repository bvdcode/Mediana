# FLAC word reads and Rice codes

[Audio comparisons](../../audio.md) · [Earlier FLAC-in-Ogg measurements](../2026-12-10-ogg-flac/README.md)

Mediana `cd4ccbaa` reads a big-endian word and decodes a complete Rice quotient
and remainder together when the code fits in the word. The incremental reader
continues across input packets and handles long codes and the end of the buffer.
Tests cover each bit offset at the word boundary, Rice parameters from both
coding methods and 33-bit side samples. All 130 selected tests pass.

## Six complete Ogg FLAC tracks

Linux x64 Native AOT .NET 11 builds use an Intel Core i5-12450H. Each
comparison alternates seven fresh-process pairs on logical CPUs 2 and 4.
Every process demuxes the complete input, decodes it and writes interleaved
S32LE. All complete outputs have identical bytes. The performance series
against FFmpeg and the series against the previous Mediana build run
independently.

Three sources are listed in the [earlier Ogg FLAC report](../2026-12-10-ogg-flac/README.md).
The same [stream-copy command](../2026-12-10-ogg-flac/README.md#whole-file-workloads)
wraps the following native sources in Ogg while preserving their FLAC frames.

| Native source | SHA-256 before wrapping in Ogg |
| --- | --- |
| [96 kHz Rice2](https://samples.ffmpeg.org/flac/24-bit_96kHz_RICE2_pop.flac) | `e376dcc1ad951227e0e78b9b0bf44f4b87c379419ea6e8d7b4216d98dd75a0a0` |
| [Mono](https://samples.ffmpeg.org/flac/short.flac) | `29e1b72e4c0bc39b0c7c0a1cfd5a1b2c46e41966210e1d0f1f276bc2bfe4b912` |
| [Six-channel](https://samples.ffmpeg.org/flac/51.flac) | `fc145cdd57e04a81d47205792b1530d54d714039a00a19179647708402cf4183` |

Medians are CPU ms / elapsed ms / peak RSS MB. The CPU change compares the
two Mediana builds in the first series.

| Input | Mediana `0eccbc09` | Mediana `cd4ccbaa` | CPU change |
| --- | ---: | ---: | ---: |
| 84.6 s stereo music | 279.9 / 225.3 / 21.2 | 236.9 / 181.9 / 21.4 | -15.4% |
| 192 kHz 24-bit stereo | 81.5 / 68.3 / 14.2 | 69.3 / 56.9 / 14.2 | -15.0% |
| FATE 48 kHz 24-bit stereo | 120.1 / 101.4 / 14.3 | 104.0 / 85.3 / 14.7 | -13.5% |
| 96 kHz 24-bit Rice2 stereo | 55.0 / 43.8 / 14.0 | 48.5 / 37.0 / 14.2 | -11.8% |
| 11.025 kHz mono | 6.2 / 6.0 / 13.4 | 6.3 / 6.1 / 13.4 | +1.2% |
| 48 kHz six-channel | 58.2 / 48.2 / 15.1 | 53.0 / 44.3 / 14.7 | -8.9% |

The mono fixture lasts 0.64 seconds and its whole-process time includes startup.

| Input | FFmpeg 6.1.1 | Mediana `cd4ccbaa` |
| --- | ---: | ---: |
| 84.6 s stereo music | 119.0 / 109.3 / 56.1 | 228.6 / 183.2 / 21.4 |
| 192 kHz 24-bit stereo | 56.4 / 52.1 / 55.5 | 69.5 / 57.7 / 14.2 |
| FATE 48 kHz 24-bit stereo | 67.8 / 60.8 / 55.3 | 103.1 / 85.3 / 14.5 |
| 96 kHz 24-bit Rice2 stereo | 49.0 / 45.0 / 55.4 | 48.3 / 37.1 / 14.2 |
| 11.025 kHz mono | 32.5 / 33.0 / 55.0 | 6.1 / 6.0 / 13.4 |
| 48 kHz six-channel | 55.4 / 52.1 / 56.2 | 55.1 / 45.7 / 14.8 |

| Input | Samples per channel | Output bytes | Output SHA-256 |
| --- | ---: | ---: | --- |
| 84.6 s stereo music | 3,730,860 | 29,846,880 | `5930e01639aca288212638c8bbae540f8ef89eb8dd3c7a40e94dd3a6a6509be3` |
| 192 kHz 24-bit stereo | 883,968 | 7,071,744 | `2c20de3de9f1761e7a877e181d77ca331d96ee4d68143ba6318d0c0b2605c84e` |
| FATE 48 kHz 24-bit stereo | 1,343,998 | 10,751,984 | `bda3de994bec845a2a6e432250b4840d120b36d1f246925509a5a20faf27c108` |
| 96 kHz 24-bit Rice2 stereo | 960,000 | 7,680,000 | `595c807628b5307d72ae025c8ce44bac7ecda62cfdc2c048569eacf5da9d509a` |
| 11.025 kHz mono | 7,078 | 28,312 | `e06d5c726ebbf3f5ec48a2dfd2e7cd79ae8675c1d19014a8ac4616e8503b8a89` |
| 48 kHz six-channel | 960,000 | 23,040,000 | `6d9a91b5dfcef9050f6235e76f8e7eb8707da52c43df927e2b9919505117a571` |

[Before/after measurement runs](before-after-measurements.jsonl) ·
[Before/after commands](before-after-metadata.json) ·
[Before/after validation](before-after-validation.jsonl) ·
[FFmpeg measurement runs](against-ffmpeg-measurements.jsonl) ·
[FFmpeg comparison commands](against-ffmpeg-metadata.json) ·
[FFmpeg comparison validation](against-ffmpeg-validation.jsonl)

## Original native FLAC files

Mediana's regular CLI decodes 17 of the 19 native FLAC files in the FATE
snapshot and FFmpeg Samples FLAC directory to the same S32LE bytes as
FFmpeg. These comparisons use the original file framing and the native
FLAC reader's byte chunks. Two inputs differ in acceptance.

- [FATE cover-art fixture](https://fate-suite.ffmpeg.org/cover_art/cover_art.flac)
  yields 8,192 samples per channel in FFmpeg. STREAMINFO declares 8,337,252.
  Mediana rejects the incomplete audio at EOF.
- [FLAC with a leading ID3v2 tag](https://samples.ffmpeg.org/flac/starts_with_id3v2.flac)
  has its FLAC signature at byte 4,291. FFmpeg decodes 721,476 samples per
  channel. The current Mediana probe selects the MPEG audio reader from
  the ID3 signature and fails when it reaches the FLAC bytes.

[Per-file hashes, sample sizes and diagnostics](native-flac-verification.jsonl)

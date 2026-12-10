# Native FLAC with ID3 framing

[Container comparisons](../../containers.md) · [Audio comparisons](../../audio.md) ·
[Earlier native FLAC coverage](../2026-12-10-flac-word-reader/README.md#original-native-flac-files)

The original [FFmpeg Samples FLAC with ID3v2](https://samples.ffmpeg.org/flac/starts_with_id3v2.flac)
is 990,195 bytes. An ID3v2.3 tag precedes the FLAC signature at offset 4,291.
The 128-byte ID3v1 trailer begins at offset 990,067. The reader exposes
seven ID3v2, six Vorbis and six ID3v1 text entries from this input and returns
exactly 721,476 decoded samples per channel at 44.1 kHz. The previous corpus
run selected MPEG audio and failed at the FLAC signature.

Media recognition reads the native signature at the extent declared by the
leading tag, including an ID3v2.4 footer when present. The shared ID3 parser
handles the same text and APIC frames for MP3 and FLAC. A tagged FLAC reader
reports ID3v1 metadata when it finds the trailer at the source end. Random
access can read it during opening. Sequential input holds the last 128
bytes until EOF. Tests verify exact signatures, read budgets, picture
retention, footer handling, single-byte reads and complete PCM output.
[ID3v2.4 tag structure](https://id3.org/id3v2.4.0-structure)

## Complete input comparisons

Seven fresh-process pairs alternate order on logical CPUs 2 and 4 of an
Intel Core i5-12450H. Mediana `e16f24b4` uses Linux x64 .NET 11 Native AOT.
FFmpeg 6.1.1 uses its native FLAC decoder. Each command demuxes the original
native file, decodes the complete audio and writes interleaved S32LE.
The other sources are the [24-bit Rice2 track](https://samples.ffmpeg.org/flac/24-bit_96kHz_RICE2_pop.flac)
and the [six-channel track](https://samples.ffmpeg.org/flac/51.flac).

Medians are CPU ms / elapsed ms / peak RSS MB.

| Source | FFmpeg | Mediana |
| --- | ---: | ---: |
| 16.36 s FLAC with ID3 | 54.0 / 51.0 / 55.4 | 41.8 / 33.4 / 13.5 |
| 10 s 96 kHz 24-bit Rice2 | 52.2 / 49.7 / 55.2 | 40.9 / 30.4 / 13.8 |
| 20 s 48 kHz six-channel | 59.0 / 55.4 / 55.6 | 51.3 / 41.0 / 14.3 |

| Source | Samples per channel | S32LE bytes | S32LE SHA-256 |
| --- | ---: | ---: | --- |
| 16.36 s FLAC with ID3 | 721,476 | 5,771,808 | `451e8269914a39da177706e5ce8c13b169481a0b0dcfc203119814c18fb812e6` |
| 10 s 96 kHz 24-bit Rice2 | 960,000 | 7,680,000 | `595c807628b5307d72ae025c8ce44bac7ecda62cfdc2c048569eacf5da9d509a` |
| 20 s 48 kHz six-channel | 960,000 | 23,040,000 | `6d9a91b5dfcef9050f6235e76f8e7eb8707da52c43df927e2b9919505117a571` |

[Individual runs](measurements.jsonl) · [Commands and input fingerprints](metadata.json) ·
[PCM validation](validation.jsonl)

## Coverage of the original native files

The Native AOT run matches the reference PCM for 18 of 19 original native
FLAC inputs in the FATE snapshot and FFmpeg Samples FLAC directory. It
verifies each input hash before reusing the FFmpeg reference PCM hashes
from the earlier scan. [Per-file checks](native-flac-verification.jsonl)

The [FATE cover-art fixture](https://fate-suite.ffmpeg.org/cover_art/cover_art.flac)
contains 8,192 audio samples per channel in its two complete frames.
STREAMINFO declares 8,337,252 samples. A complete audio decode through
Mediana reports truncation. Probe reports nine text tags. The `cover`
command extracts the same 19,650 JPEG bytes as FFmpeg stream copy, with
SHA-256 `bd7c1a5f183601da2aeafb638cc3af7768a8f60980648e303576bc0147bcad76`.

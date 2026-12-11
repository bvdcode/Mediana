# VP9 WebM with HDR10+ packet metadata

[Matroska packet additions](../../../matroska-ebml.md) ·
[WebM BlockAddID](https://www.webmproject.org/docs/container/#BlockAddID) ·
[RFC 9559, MaxBlockAdditionID](https://www.rfc-editor.org/rfc/rfc9559.html#section-5.1.4.1.16) ·
[Original FATE input](https://fate-suite.ffmpeg.org/mkv/hdr10_plus_vp9_sample.webm)

The original 14,032-byte file has one 1280 × 720, 10-bit VP9 picture and
BlockAddID 4 without MaxBlockAdditionID. The earlier reader rejects the
packet. The compatible WebM reader uses the registered VP9 ITU-T T.35
identifier and reports the missing declaration once per track. The packet
API returns the original 64 bytes, with the same SHA-256 in sequential
and indexed reads. A positive track maximum applies in both modes.
Strict mode requires the declaration.

All 207 selected Matroska, VP8 and VP9 tests pass. The CLI reports
VP9 Profile 2 and produces an sRGB PNG at 1280 × 720. The preview applies
the existing compatible BT.709 interpretation for the unspecified
source color labels. The packet API exposes the dynamic metadata bytes.

## Native decode

Linux x64 .NET 11 Native AOT `520fb8bf` and FFmpeg 6.1.1 decode the
published source directly. The complete native 10-bit YUV frame,
presentation timestamp and 40 ms duration match. A separate comparison
matches all 2,027 picture hashes and clocks across 225 original FATE VP9
WebM vectors against the preceding Mediana build. Three fresh-process
pairs use logical CPU 2 of the Intel Core i5-12450H. The single-frame
measurements include process startup.

| Decoder | CPU | Elapsed | Peak RSS |
| --- | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 49.7 ms | 50.7 ms | 59.1 MB |
| Mediana | 26.6 ms | 27.4 ms | 23.5 MB |

[Packet verification](packet-verification.json) · [Process measurements](measurements.jsonl) ·
[Frame validation](validation.jsonl) · [Commands and fingerprints](metadata.json) ·
[FATE regression inputs](fate-verification.jsonl)

# FATE AV1 elementary streams and Matroska base layer

[AV1 reports](../../reports-av1.md) · [IVF comparisons](../2026-12-10-ivf-fate/README.md) ·
[Matroska packet API](../../../matroska-ebml.md)

The three original [FATE files](https://fate-suite.ffmpeg.org/) decode to EOF.
All 41 native frame hashes match FFmpeg 6.1.1 with libdav1d, including planar
RGB on the High-profile still picture. The two elementary streams carry no
container timestamps or durations. The comparison leaves those Mediana values
unknown.

The Matroska file carries 30 AV1 base-layer packets and 30 ITU-T T.35
BlockAdditional payloads for LCEVC. Compatible mode recovers absent
BlockDuration values from the declared period and reports one warning. All
51,251 bytes of packet side data match the original EBML payloads. The opening
track exposes BlockAddID 4 with mapping type 4. This verifies AV1 base-layer
reconstruction. LCEVC enhanced reconstruction remains open.
[RFC 9559 BlockAdditions](https://www.rfc-editor.org/rfc/rfc9559.html#section-5.1.3.5.2) ·
[Per-packet side-data hashes](block-additional.json)

Mediana retains the declared 33,333,333 ns frame period. Every presentation
time rounds to the corresponding FFmpeg millisecond tick. The maximum absolute
presentation and duration differences are respectively 333,343 ns and
333,333 ns. The CLI creates 428×240 PNG previews at the opening and after a
700 ms seek with the usual compatibility diagnostics.
[Timing checks](matroska-timing.json)

## Paired Native AOT measurements

Five alternating fresh-process pairs use logical CPUs 2 and 4 on an Intel
Core i5-12450H. Mediana `8f5bb0ad` uses Linux x64 .NET 11 Native AOT. Both
commands decode to native frame hashes. FFmpeg uses a two-thread allowance
for libdav1d and one rawvideo output thread. These short measurements include
process startup. Values in the table are medians.

| FATE input | Pictures / native bytes | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: |
| High RGB low-overhead OBU, 256×256 | 1 / 196,608 | 35.6 ms / 36.1 ms / 54.8 MB | 26.0 ms / 26.2 ms / 18.9 MB |
| Main Annex B, 300×300 | 10 / 1,350,000 | 45.5 ms / 44.9 ms / 56.9 MB | 53.6 ms / 56.1 ms / 20.2 MB |
| Main Matroska with LCEVC side data, 428×240 | 30 / 4,622,400 | 64.8 ms / 58.4 ms / 57.5 MB | 202.1 ms / 199.3 ms / 22.3 MB |

[Process measurements](measurements.jsonl) · [Frame validation](validation.jsonl) ·
[Commands and fingerprints](metadata.json)

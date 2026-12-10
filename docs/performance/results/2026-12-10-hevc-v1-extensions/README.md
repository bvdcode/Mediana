# HEVC version 1 parameter-set extensions

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Previous complete FATE inventory](../2026-12-10-hevc-precision-range/README.md)

The April 2013 edition of H.265 defines one extension flag in each SPS
and PPS. When the flag is set, its extension data is opaque up to the
RBSP stop bit. Later editions use the first eight bits for extension flags
and reserved fields.
[H.265 (04/2013) §§7.3.2.2, 7.3.2.3, 7.4.3.2 and 7.4.3.3](https://www.itu.int/rec/T-REC-H.265-201304-S/en) ·
[H.265 §§7.3.2.2, 7.3.2.3 and Annex A](https://www.itu.int/rec/T-REC-H.265)

Compatible validation recognizes short extension payloads for the original
4:2:0 profiles. It also recognizes a PPS that sets all four modern extension
flags with additional reserved bits and declares Range Extensions fields
forbidden by the active SPS profile. The reader checks the RBSP stop bit
and reports the interpretation. Strict validation uses the current syntax.
The layer-zero slice header reader skips reserved flags as required by
H.265 §7.4.7.1 and validates the remaining slice and entropy alignment.

HM 10.0 decodes both original FATE streams directly. The sample bytes also
match the published ITU digests for `PS_B_VIDYO_3` and `EXT_A_ericsson_4`.
FFmpeg 6.1.1 reports a PPS overread for `PS_A_VIDYO_3` and completes all 25
pictures. Its output matches the same published digest. FFmpeg 6.1.1 and
HM 18.0 reject the original Ericsson SPS.
[HM 10.0 source](https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-10.0) ·
[ITU HEVC conformance files](https://www.itu.int/wftp3/av-arch/jctvc-site/bitstream_exchange/)

## Paired complete decode

Five alternating fresh-process pairs use logical CPUs 2 and 4 of an Intel
Core i5-12450H. Mediana runs under .NET 11 Native AOT on Linux x64. Both
systems decode the same originals to native YUV and complete at EOF.
Values are medians. These short streams include process startup.
HM 10.0 uses its Release decoder built with GCC 13.3 after removing
`-Werror` from the bundled makefile.

| Original input | Pictures | Input bytes | Native YUV bytes | HM CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: | ---: |
| `PS_A_VIDYO_3.bit` | 25 | 17,058 | 3,744,000 | 36.4 ms / 37.0 ms / 17.2 MB | 35.8 ms / 33.9 ms / 15.7 MB |
| `EXT_A_ericsson_3.bit` | 3 | 27,620 | 449,280 | 13.4 ms / 13.7 ms / 10.1 MB | 20.4 ms / 20.1 ms / 15.2 MB |

The earlier build `9efcfcdf` rejects the PPS and SPS respectively before its
first output frame. The updated build `053d4eb8` emits one warning per
stream. Both outputs match HM 10.0 byte for byte in every repetition.
The CLI probes both originals and exports a 416×240 PNG from each with the
version 1 extension warning. All 194 HEVC tests pass.
[Measurements](measurements.jsonl) · [Validation](validation.jsonl) ·
[Commands and fingerprints](metadata.json) · [Earlier diagnostics](baseline-unsupported.jsonl)

## Previously supported inputs

Five further before-and-after process pairs check the original Main control
and a Main 4:2:2 10 inter stream. All native frame hashes match. Annex B
supplies no container timestamps.

| Input | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| `PS_B_VIDYO_3.bit` | 35.7 ms / 35.6 ms / 20.2 MB | 34.7 ms / 34.4 ms / 20.2 MB |
| `Main_422_10_A_RExt_Sony_1.bin` | 2255.3 ms / 2252.9 ms / 92.4 MB | 2260.4 ms / 2262.3 ms / 92.4 MB |

[Measurements](control-measurements.jsonl) · [Validation](control-validation.jsonl) · [Commands](control-metadata.json)

## Full FATE inventory

**184 of 188 streams** produce exact native output across 9,314 pictures.
181 streams retain their previous FFmpeg comparisons. Three streams match
HM and published digests. The same four `MVHEVCS` streams remain outside
single-layer decoding. Their inputs are identical to the corresponding ITU
archives. FFmpeg 6.1.1 produces view 0 and matches its published digest on
all four. Full multiview verification requires both view outputs.
[Per-input verification](fate-verification.jsonl) · [Published multiview digests](multiview-reference.jsonl)

# H.264 MBAFF chroma DC prediction on ITU AVC

The [ITU AVCv1 collection](https://www.itu.int/wftp3/av-arch/jvt-site/draft_conformance/AVCv1/)
contains `CAMACI3_Sony_C.zip`. It carries an Annex B Main-profile stream
with 17 visible pictures, 192 × 128, CABAC I/P/B, MBAFF and constrained intra
prediction. The input is the original `CAMACI3_Sony_C.jsv` member.

## Correction

Before the fix, all luma planes matched the archive's reconstructed YUV.
Cb or Cr differed in 13 pictures. In the picture with POC 1, the first
difference persisted with deblocking disabled in both decoders. Its
bottom field macroblock 55 uses intra chroma DC. The upper and lower four
left-hand samples belong to separate frame macroblocks. The upper group
belongs to an inter macroblock, while the lower group belongs to an intra
macroblock.

The previous predictor applied one availability result to the entire left
edge. The updated predictor checks each four-sample reference group, then
uses the existing DC sums and rounding. This also handles the longer left
edge in 4:2:2. The rules are specified in clauses 8.3.4 and 8.3.4.1 of
[ITU-T H.264 V16](https://www.itu.int/rec/T-REC-H.264-202606-I/en).

All 17 pictures now match both FFmpeg and the packaged reconstructed YUV.
The complete native output SHA-256 is
`1eb1c1ebe5ee9276aeda294fa742e9ea3a88e26d8e269a05cfdcda73bd3d46a3`.
A diagnostic copy with deblocking disabled in every slice also matches
FFmpeg for all 17 pictures.

## Paired decode measurements

Both Mediana builds use Linux x64 .NET 11 Native AOT. Five alternating
fresh-process pairs per input run on CPUs 2 and 4 of an Intel Core
i5-12450H, with RAM-backed input and output. The FFmpeg 6.1.1 reference
uses one decoder thread and one output thread. The pipeline decodes every
picture and writes SHA-256 for its native visible samples. Annex B does
not supply container timestamps.

The before-and-after series compares Mediana `dbf8f0d1` and `ec1246de`.
These short vectors include process startup. Values are medians and observed
ranges.

| Input | Decoder | CPU (ms) | Elapsed (ms) | Peak RSS (MB) |
| --- | --- | ---: | ---: | ---: |
| CAMACI3 Sony | Mediana before | 38.01 (36.96–41.50) | 37.76 (36.75–41.88) | 19.79 (19.66–20.05) |
| CAMACI3 Sony | Mediana after | 37.50 (36.50–39.13) | 37.15 (36.89–38.91) | 19.92 (19.66–20.05) |
| HCAMFF1 MBAFF | Mediana before | 48.02 (47.60–50.45) | 48.15 (47.65–51.87) | 20.84 (20.71–21.50) |
| HCAMFF1 MBAFF | Mediana after | 50.59 (47.24–57.78) | 50.30 (47.48–57.67) | 20.97 (20.71–21.10) |
| Hi422FR15, 10-bit | Mediana before | 17.99 (17.58–18.44) | 18.20 (17.85–18.45) | 21.36 (21.10–21.36) |
| Hi422FR15, 10-bit | Mediana after | 18.30 (17.73–19.04) | 18.08 (17.86–19.44) | 21.23 (21.10–21.36) |

The two control streams produce identical native frame hashes before and
after. Both also match FFmpeg. On CAMACI3, the difference from FFmpeg
decreases from 13 frames to zero.

[FFmpeg comparisons](measurements.jsonl) · [Frame validation](validation.jsonl) ·
[Run commands](metadata.json) · [Before-and-after comparisons](before-after-measurements.jsonl) ·
[Before-and-after validation](before-after-validation.jsonl) · [Before-and-after commands](before-after-metadata.json)

## AVCv1 and FRExt recheck

The same 201 members from the [original inventory](../2026-12-06-avc-itu/README.md)
were checked at `ec1246de`. Mediana and FFmpeg match all 18,875 visible
pictures on the 189 streams that Mediana decodes to EOF. CAMACI3 is the only
stream whose Mediana framehash output changed. The same twelve streams
still require additional H.264 tools.
[Per-member results](inventory-recheck.jsonl)

The [sustained 720p MBAFF comparison](sustained/README.md) measures the same
change on the complete 120-picture UVG Bosphorus excerpt.

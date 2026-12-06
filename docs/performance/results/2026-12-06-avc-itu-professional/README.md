# H.264 Annex B decoding on ITU Professional Profiles

[H.264 Annex B comparisons](../../video-avc-annexb.md) ·
[AVCv1 and Fidelity Range Extensions](../2026-12-06-avc-itu/README.md) ·
[14-bit 4:4:4 follow-up](../2026-12-06-avc-itu-444-14bit/README.md)

The [ITU Professional Profiles collection](https://www.itu.int/wftp3/av-arch/jvt-site/draft_conformance/Professional_profiles/)
contains 38 Annex B streams. The inventory identifies each original stream by
archive member and SHA-256. The 27 ZIP archives contain bitstreams and
descriptive notes. The 11 loose bitstreams also lack packaged YUV references.
Comparisons use native visible samples from FFmpeg 6.1.1.

## Coverage

| Profile family | Streams | Native pictures matching FFmpeg | Boundaries observed |
| --- | ---: | ---: | --- |
| High 10 Intra | 7 | 70 | All seven 10-bit 4:2:0 streams match |
| High 4:2:2 Intra | 7 | 70 | All seven 10-bit 4:2:2 streams match |
| CAVLC 4:4:4 Intra | 7 | — | 14-bit samples. Four streams also use separate colour planes |
| High 4:4:4 Intra | 7 | — | 14-bit samples. Four streams also use separate colour planes |
| High 4:4:4 Predictive | 10 | — | 14-bit samples. Five streams also use separate colour planes |

Mediana `ec1246de` rejects the 24 14-bit streams. The first diagnostic is the unsupported
sample depth in 21 streams and unsupported slice groups in three. The latter
three also signal transform bypass in their opening SPS. FFmpeg decodes all 11
streams that code the colour components jointly. Its decoder reports that it
cannot decode the 13 streams with separate colour planes.

The [stream inventory](inventory.jsonl) includes the opening SPS and PPS fields
reported by FFmpeg's `trace_headers` bitstream filter and the outcome of each
decode attempt. The bitstreams have no container timestamps.

## Repeated comparisons

Mediana `ec1246de` uses .NET 11 Native AOT. Five alternating fresh-process
pairs run on logical CPUs 2 and 4 of an Intel Core i5-12450H. FFmpeg uses one
decoder thread and one output thread. Each invocation reads the complete input
and writes native frame hashes. The table shows medians. Peak RSS uses decimal
MB. All ten pictures per input match in every pair.

| Input | Profile and resolution | Input bytes | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | --- | ---: | ---: | ---: |
| `PPH10I2_Panasonic_A.264` | High 10 Intra, 720p | 1,850,742 | 372 ms / 350 ms / 70 MB | 416 ms / 420 ms / 35 MB |
| `PPH10I7_Panasonic_A.264` | High 10 Intra, 1080p | 2,278,978 | 563 ms / 495 ms / 83 MB | 1,439 ms / 1,437 ms / 45 MB |
| `PPH422I2_Panasonic_A.264` | High 4:2:2 Intra, 720p | 2,239,379 | 446 ms / 412 ms / 75 MB | 521 ms / 521 ms / 34 MB |
| `PPH422I7_Panasonic_A.264` | High 4:2:2 Intra, 1080p | 2,534,086 | 701 ms / 578 ms / 94 MB | 1,720 ms / 1,730 ms / 63 MB |

[Process measurements](measurements.jsonl) · [Frame validation](validation.jsonl) ·
[Input hashes and exact commands](metadata.json)

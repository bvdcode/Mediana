# Monochrome H.264 decoding

[H.264 reports](../../reports-avc.md) · [Annex B workloads](../../video-avc-annexb.md) ·
[MP4 workloads](../../video-avc.md) · [AVC conformance inventory](../2026-12-06-avc-itu/README.md)

Mediana decodes `chroma_format_idc = 0` as a single native luma plane.
Macroblock syntax uses luma-only coded patterns and explicit weighted prediction
reads only luma weights. Inter prediction, PCM, residuals and deblocking process
the coded planes. The output retains its native bit depth, crop and available
timestamps. The two synthetic MP4 fixtures verify sequential playback and reverse
seeks through CAVLC eight-bit and CABAC ten-bit I/P/B pictures.
[ITU-T H.264 sections 7.3.3.2, 7.3.5 and 9.1.2](https://www.itu.int/rec/T-REC-H.264-202606-I/en)

## Independent decode

Five alternating fresh-process pairs run each workload on logical CPU 0 of an
Intel Core i5-12450H. Mediana uses Linux x64 .NET 11 Native AOT. FFmpeg 6.1.1
uses one decoder thread and one output thread. `extractplanes=y` selects the
native luma samples directly. Each process reads the complete compressed input
and writes SHA-256 picture checksums in display order.

| Input | Encoded bytes | Pictures | FFmpeg CPU / elapsed / RSS | Mediana CPU / elapsed / RSS |
| --- | ---: | ---: | ---: | ---: |
| HPCAMOLQ_BRCM_B | 1,828,198 | 100 | 241.4 ms / 246.6 ms / 60.5 MB | 311.5 ms / 312.0 ms / 22.5 MB |
| HPCVMOLQ_BRCM_B | 1,858,929 | 100 | 128.2 ms / 129.2 ms / 59.0 MB | 174.5 ms / 174.9 ms / 22.5 MB |
| test7a43 monochrome stream | 1,115,919 | 43 | 170.3 ms / 171.3 ms / 63.4 MB | 119.3 ms / 119.8 ms / 31.6 MB |
| 48×32 ten-bit MP4 | 2,547 | 12 | 38.3 ms / 39.4 ms / 57.6 MB | 8.4 ms / 8.8 ms / 20.1 MB |

All 243 ITU pictures match both FFmpeg and the luma in the packaged ITU YUV.
All twelve ten-bit MP4 pictures match FFmpeg with the same PTS and duration.
The elementary streams have no container clock. `probe` reports monochrome
and luma precision on the original CABAC input, and the CLI produces a 352×288 PNG.

## Colour decode regression

All 189 previously matched AVCv1 and FRExt streams reproduce the tracked frame
hash output across 18,875 pictures. The three newly decoded original files bring
verified coverage to 192 of the 201 inputs in the same inventory.

| Input | Pairs | Pictures | Before CPU / elapsed / RSS | After CPU / elapsed / RSS |
| --- | ---: | ---: | ---: | ---: |
| CAMACI3 colour MBAFF | 5 | 17 | 42.6 ms / 43.1 ms / 20.7 MB | 43.1 ms / 43.6 ms / 20.7 MB |
| HPCALQ_BRCM_B colour High | 10 | 300 | 649.4 ms / 649.9 ms / 26.5 MB | 645.9 ms / 646.4 ms / 26.6 MB |

[Measurements](measurements.jsonl) · [Frame checks](validation.jsonl) ·
[Inputs](inputs.jsonl) · [Build and run settings](metadata.json) ·
[Per-file regression](regression.jsonl)

## Reproduction

Extract the original bitstream members from the [ITU FRExt archives](https://www.itu.int/wftp3/av-arch/jvt-site/draft_conformance/FRExt/)
listed in the input manifest. The [ten-bit MP4 fixture](../../../../tests/Mediana.Tests/Data/Mp4/avc-monochrome-cabac10.mp4)
is included with the codec tests.

```sh
taskset -c "$cpu" Mediana.OperationComparison video-corpus input.264 mediana.framehash 0
taskset -c "$cpu" ffmpeg -nostdin -v error -xerror -threads 1 -filter_threads 1 \
  -i input.264 -map 0:v:0 -an -vf extractplanes=y -threads 1 -c:v rawvideo \
  -fps_mode passthrough -f framehash reference.framehash
```

Compare decoded lengths and hashes in display order. With MP4, also compare
PTS and frame durations in the time base declared at the top of each output.

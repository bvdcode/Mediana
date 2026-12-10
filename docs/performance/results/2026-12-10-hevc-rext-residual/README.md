# HEVC Range Extensions residual coding

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Earlier Range Extensions coverage](../2026-12-10-hevc-rext/README.md)

Mediana `be39f4f1` handles transform skip block sizes signalled in the PPS,
4×4 intra residual rotation, transform skip significance contexts and implicit
and explicit residual DPCM. Adaptive Rice statistics follow the CABAC substream
through dependent segments and WPP synchronization. High-precision prediction
offsets are parsed and applied in component sample units.
[H.265 §7.3.8.11, §8.6.2, §8.6.5 and §9.3.3.11](https://www.itu.int/rec/T-REC-H.265)

## Paired complete decode

Three alternating fresh-process pairs use .NET 11 Linux x64 Native AOT and
FFmpeg 6.1.1 on logical CPUs 2 and 4 of an Intel Core i5-12450H. FFmpeg uses
two decoder threads, one rawvideo thread and unaligned conformance cropping.
The decoders emit native picture SHA-256 checksums in display order. Annex B
carries no container timestamps or durations.

| ITU stream | Encoded bytes | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| `ExplicitRdpcm_A_BBC_1`, 720p25 4:4:4 | 2,996,252 | 600 | 5.923 s / 4.813 s / 127.9 MB | 6.061 s / 6.055 s / 51.4 MB |
| `TSCTX_10bit_RExt_SHARP_1`, 1080p 4:4:4 | 604,531 | 9 | 0.608 s / 0.465 s / 229.2 MB | 0.736 s / 0.735 s / 89.4 MB |
| `CCP_10bit_RExt_QCOM_1`, 1080p 4:4:4 | 109,026 | 9 | 0.555 s / 0.453 s / 264.6 MB | 0.459 s / 0.455 s / 100.7 MB |
| `GENERAL_10b_444_RExt_Sony_2`, full stream | 510,412 | 12 | 0.160 s / 0.124 s / 77.7 MB | 0.237 s / 0.236 s / 20.7 MB |

All 630 picture sizes and hashes match in each pair. The BBC archive contains
a digest list for a different input, so its comparison uses the independent
FFmpeg decode. Earlier Mediana `0e5666f5` rejects each complete input at SPS
validation.

Mediana also reproduces the published ITU YUV digests for
`GENERAL_10b_444_RExt_Sony_2` (`079dd98d0cb2ab8fe26475a2e946fe53`),
`TSCTX_10bit_RExt_SHARP_1` (`a3015d8f4bd0a90645514bcf2e1fa8a7`) and
`CCP_10bit_RExt_QCOM_1` (`363f55fc6097a3bb7525392b87a6498a`).

[Measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Inputs and commands](metadata.json) · [ITU digest verification](native-digests.jsonl)

## Corpus coverage

On the 49 complete ITU RExt inputs, the number matching FFmpeg rises from
7 to 17, covering 718 pictures in total. Mediana stops on 24 files that FFmpeg
completes and both decoders stop on eight. The Mediana-only failures report
component bit depths (12), high throughput profile 5 (9), extended transform
precision (2) and monochrome output (1).
[Per-file ITU results](itu-coverage.jsonl)

On all 188 FATE inputs, 160 files and 8,769 pictures match FFmpeg. The new
matches are `ADJUST_IPRED_ANGLE_A_RExt_Mitsubishi_1` and `QMATRIX_A_RExt_Sony_1`,
with three and twenty pictures. The other 186 files retain their prior outcomes.
Mediana stops on 26 files that FFmpeg completes, and both stop on two.
[Per-file FATE results](fate-coverage.jsonl)

## Before and after on previously supported inputs

The two revisions output identical frame hashes on the Main 4:2:0 WPP stream
and the Main 4:2:2 10 stream. CPU and elapsed time are within 1% in the three
pairs against FFmpeg.

| Input | Mediana before CPU / elapsed / peak RSS | Mediana after CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| `DSLICE_B_HHI_5`, Main 4:2:0 | 1.226 s / 1.224 s / 49.3 MB | 1.230 s / 1.229 s / 48.9 MB |
| `Main_422_10_A_RExt_Sony_1` | 2.445 s / 2.445 s / 92.7 MB | 2.454 s / 2.454 s / 99.0 MB |

Five direct alternating 4:2:2 pairs give 92.4 MB and 84.1 MB median peak RSS,
respectively. The revised binary spans 83.8–100.0 MB across those runs.
The maximum live decoder buffers at frame delivery are 56,950,784 bytes in
every direct pair. The two series show different directions for peak process
RSS on that input.

[Before measurements](regression-before-measurements.jsonl) · [After measurements](regression-after-measurements.jsonl) ·
[Direct alternating measurements](alternating-422-measurements.jsonl) ·
[Direct frame verification](alternating-422-validation.jsonl) · [Direct commands](alternating-422-metadata.json) ·
[Decoder buffer counters](alternating-422-buffers.jsonl)

[Subsequent twelve-bit and extended transform precision coverage](../2026-12-10-hevc-depth/README.md)

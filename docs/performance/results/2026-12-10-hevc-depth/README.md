# HEVC twelve-bit decoding and extended transform precision

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Earlier Range Extensions coverage](../2026-12-10-hevc-rext-residual/README.md)

Mediana `86c92f12` preserves twelve-bit samples when decoding and publishing
native 4:2:0, 4:2:2 and 4:4:4 pictures. SAO offset magnitudes use the
specified ten-bit cap, with separate PPS scale factors for luma and chroma.
The extended transform precision flag changes the coefficient range,
rounding and residual clipping for eight-, ten- and twelve-bit samples.
[ITU-T H.265](https://www.itu.int/rec/T-REC-H.265)

## Paired complete decode

Three alternating fresh-process pairs use .NET 11 Linux x64 Native AOT and
FFmpeg 6.1.1 on logical CPUs 2 and 4 of an Intel Core i5-12450H. FFmpeg uses
two decoder threads, one rawvideo thread and unaligned conformance cropping.
Both decoders process the complete input and write native picture SHA-256
checksums in display order. All picture sizes and hashes match in all pairs.
The elementary streams carry no container timestamps or durations.

| ITU stream | Encoded bytes | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| `GENERAL_12b_420_RExt_Sony_1` | 57,176 | 1 | 0.055 s / 0.055 s / 72.2 MB | 0.024 s / 0.024 s / 19.7 MB |
| `GENERAL_12b_422_RExt_Sony_1` | 139,893 | 2 | 0.077 s / 0.076 s / 81.0 MB | 0.048 s / 0.047 s / 19.7 MB |
| `GENERAL_12b_444_RExt_Sony_2` | 1,185,165 | 14 | 0.238 s / 0.174 s / 79.2 MB | 0.363 s / 0.361 s / 21.5 MB |
| `SAO_A_RExt_MediaTek_1` | 1,466,031 | 8 | 1.332 s / 1.006 s / 364.6 MB | 1.564 s / 1.564 s / 158.3 MB |
| `ExplicitRdpcm_B_BBC_2` | 37,270,214 | 150 | 21.500 s / 12.096 s / 561.7 MB | 31.302 s / 31.300 s / 275.8 MB |
| `EXTPREC_MAIN_444_16_INTRA_8BIT_RExt_Sony_1` | 185,530 | 2 | 0.080 s / 0.073 s / 81.3 MB | 0.063 s / 0.063 s / 19.9 MB |

The 150-picture RDPCM comparison processes 3,686,400,000 bytes of native
samples. Mediana takes 2.59× the elapsed time and 1.46× the CPU time at 49%
of FFmpeg peak RSS. The single- and two-picture measurements include
process startup.

Earlier Mediana `be39f4f1` rejects the five twelve-bit inputs at parameter
validation and the eight-bit input at extended precision validation.
[Earlier diagnostics](before-new-cases.jsonl)

[Measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Input hashes and commands](metadata.json)

The three general twelve-bit inputs and the scaled SAO input also match
FFmpeg in a managed build with `DOTNET_EnableHWIntrinsic=0`.
[Scalar frame verification](scalar-coverage.jsonl)

## Published ITU reconstruction digests

The three general twelve-bit inputs and the three Sony extended precision
inputs reproduce the native YUV MD5 published alongside each ITU bitstream.
Each extended precision input has two 400×384 pictures. FFmpeg 6.1.1 matches
both eight-bit pictures. At ten and twelve bits its first picture matches
Mediana and its second picture differs. Mediana's full two-picture output
matches the published ITU digest at both bit depths.
[ITU Range Extensions conformance streams](https://www.itu.int/wftp3/av-arch/jctvc-site/bitstream_exchange/draft_conformance/RExt/)

[Bitstream, ITU reconstruction and decoder digests](native-digests.jsonl)

## ITU corpus coverage

Across all 49 locally indexed ITU Range Extensions inputs, 28 match FFmpeg
in all 925 pictures, up from 17 files and 718 pictures. Two additional inputs
match the ITU reconstruction digests and differ from FFmpeg. FFmpeg decodes
eleven inputs that Mediana rejects, comprising nine High Throughput profile
declarations and two monochrome layouts. Both decoders stop on eight inputs.
Actual sixteen-bit samples remain outside current Mediana coverage.
[Per-file ITU results](itu-coverage.jsonl)

## FATE corpus coverage

Of all 188 FATE HEVC inputs, 163 files and 8,780 native pictures match FFmpeg.
The previous revision matched 160 files with 8,769 pictures. The added
matches are `IPCM_B_RExt_NEC`, `PERSIST_RPARAM_A_RExt_Sony_3` and
`SAO_A_RExt_MediaTek_1`. Mediana stops on 23 files that FFmpeg completes.
Both decoders stop on two files.
[Per-file FATE results](fate-coverage.jsonl)

## Before and after on previously supported streams

Both revisions produce identical complete frame hash output. The elapsed
time medians differ by less than 2% on both streams.

| Input | Mediana before CPU / elapsed / peak RSS | Mediana after CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| `DSLICE_B_HHI_5` | 1.239 s / 1.240 s / 49.0 MB | 1.219 s / 1.219 s / 49.4 MB |
| `Main_422_10_A_RExt_Sony_1` | 2.436 s / 2.437 s / 92.0 MB | 2.439 s / 2.443 s / 84.0 MB |

[Before measurements](regression-before-measurements.jsonl) · [After measurements](regression-after-measurements.jsonl) ·
[Before frame checks](regression-before-validation.jsonl) · [After frame checks](regression-after-validation.jsonl) ·
[Before commands](regression-before-metadata.json) · [After commands](regression-after-metadata.json)

[Subsequent monochrome decoding and corpus coverage](../2026-12-10-hevc-monochrome/README.md)

# HEVC fourteen- and sixteen-bit reconstruction

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Earlier High Throughput coverage](../2026-12-10-hevc-high-throughput/README.md)

Mediana preserves native fourteen- and sixteen-bit samples as unsigned
words. The inverse transform widens its accumulator when the coefficient
bound requires it. Inter prediction caps the first filter shift at four,
keeps at least two prediction headroom bits and uses 32-bit intermediate
samples for the two new depths. The existing 8-, 10- and 12-bit interpolation
continues using its signed 16-bit working storage.
[ITU-T H.265 §8.5.3.3 and §8.6.4](https://www.itu.int/rec/T-REC-H.265)

## Independent reconstruction

Six complete sixteen-bit ITU streams match the YUV digest published with
each bitstream and the output of HM 18.0 with high bit depth enabled.
They cover Monochrome 16, Main Range Extensions and High Throughput,
including extended precision, wavefront rows, tiles and dependent slice
segments. FFmpeg 6.1.1 stops on their sixteen-bit SPS.
[Input and reconstruction digests](native-digests.jsonl)

Two synthetic HM fixtures at fourteen and sixteen bits verify sixteen B
pictures per file against the encoder reconstruction and independent HM
decoding. The CLI produces PNG previews from the sixteen-bit
monochrome ITU stream and the fourteen-bit color fixture.
[CLI preview checks](cli-previews.jsonl)

The fourteen-bit profile is High Throughput 4:4:4.
HM uses its Main Range Extensions development configuration for the
sixteen-bit inter stream. [Fixture preparation](../../../../tests/Mediana.Codecs.Hevc.Tests/Data/README.md)

## Paired complete decode

Three alternating fresh-process pairs use .NET 11 Linux x64 Native AOT
and HM 18.0 Release with high bit depth enabled. Both processes run on
logical CPUs 2 and 4 of an Intel Core i5-12450H. Both read to EOF and write
native visible samples in display order. Bytes are compared outside timing.
Raw Annex B carries no container timing. Earlier Mediana `685dfe7b`
stops at SPS validation. [Earlier diagnostics](baseline-diagnostics.jsonl)

The sustained High Throughput case uses the first 120 pictures of
[Xiph Foreman CIF](https://media.xiph.org/video/derf/y4m/foreman_cif.y4m),
SHA-256 `b0e3c35eff9fe1da91521a02eb9f0e3ef4bc5aec341ecef1567cd87f1711267b`.
FFmpeg 6.1.1 prepares sixteen-bit planar 4:4:4 input. HM encodes that raw
sequence at a nominal 30 fps with CABAC bypass alignment and extended
transform precision.

```sh
ffmpeg -nostdin -v error -xerror -filter_threads 1 -threads 1 \
  -i foreman_cif.y4m -frames:v 120 -pix_fmt yuv444p16le \
  -c:v rawvideo -threads 1 -f rawvideo foreman444p16.yuv
TAppEncoder -c cfg/encoder_intra_high_throughput_rext.cfg \
  -i foreman444p16.yuv -b foreman-high-throughput-444p16.hevc \
  -o foreman-recon.yuv -wdt 352 -hgt 288 -fr 30 -f 120 -q 26 \
  --InputChromaFormat=444 --ChromaFormatIDC=444 \
  --InputBitDepth=16 --InternalBitDepth=16 --OutputBitDepth=16 \
  --MaxBitDepthConstraint=16 --AlignCABACBeforeBypass=1 --ExtendedPrecision=1
```

| Input | Encoded bytes | Pictures | HM CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| ITU Monochrome 16 | 536,345 | 7 | 0.106 s / 0.106 s / 15.2 MB | 0.102 s / 0.103 s / 15.9 MB |
| ITU Main Range Extensions 4:4:4 16-bit | 5,436,752 | 16 | 0.597 s / 0.597 s / 33.3 MB | 0.752 s / 0.749 s / 24.0 MB |
| ITU High Throughput 4:4:4 16-bit | 5,457,180 | 16 | 0.495 s / 0.495 s / 33.3 MB | 0.744 s / 0.744 s / 24.5 MB |
| ITU High Throughput WPP and tiles 16-bit | 476,592 | 4 | 0.130 s / 0.135 s / 19.9 MB | 0.147 s / 0.146 s / 16.8 MB |
| HM High Throughput 4:4:4 14-bit inter | 9,296 | 17 | 0.040 s / 0.041 s / 21.5 MB | 0.018 s / 0.017 s / 15.1 MB |
| HM development 4:4:4 16-bit inter | 14,182 | 17 | 0.040 s / 0.040 s / 21.2 MB | 0.019 s / 0.018 s / 15.2 MB |
| Xiph Foreman High Throughput 16-bit intra | 1,047,604 | 120 | 0.818 s / 0.818 s / 24.7 MB | 1.169 s / 1.154 s / 18.1 MB |

All 197 pictures match across every pair. On Foreman, Mediana uses
1.41× HM elapsed time and 73% of its peak RSS. The full native decode
also matches the encoder reconstruction. [Foreman hashes](xiph-input.json)

[HM build and hashes](../2026-12-10-hevc-high-throughput/hm-reference.json) ·
[Measurements](measurements.jsonl) · [Complete output validation](validation.jsonl) ·
[Input hashes and commands](metadata.json)

## Corpus coverage

Of 49 ITU Range Extensions files, Mediana matches FFmpeg on 31 and
matches the published ITU digests and HM on 16 more. The two remaining
files use unequal luma and chroma sample depths. One uses 12-bit luma
with 8-bit chroma. The other uses 8-bit luma with 12-bit chroma.
[Per-file ITU results](itu-coverage.jsonl) · [Mixed-depth HM reference](mixed-depth-reference.jsonl)

[Subsequent verification of both mixed-precision streams](../2026-12-10-hevc-mixed-depth/README.md)

The full FATE rerun retains 164 of 188 matches and 8,783 matching
pictures. The other inputs retain their prior outcomes.
[Per-file FATE results](fate-coverage.jsonl) ·
[Subsequent legacy parameter coverage](../2026-12-10-hevc-fate-legacy/README.md)

## Before and after on previously supported streams

Five alternating direct pairs compare the two Mediana builds.
Every native frame hash matches. The 4:2:2 10-bit control uses 2.7% more
CPU and its median peak RSS remains 92.4 MB.

| Input | Mediana before CPU / elapsed / peak RSS | Mediana after CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| `DSLICE_B_HHI_5.bit` | 1.224 s / 1.223 s / 49.0 MB | 1.226 s / 1.225 s / 49.3 MB |
| `Main_422_10_A_RExt_Sony_1.bin` | 2.404 s / 2.401 s / 92.4 MB | 2.469 s / 2.466 s / 92.4 MB |

[Direct timings](direct-regression-measurements.jsonl) · [Validation](direct-regression-validation.jsonl) · [Commands](direct-regression-metadata.json)
· [Baseline FFmpeg pairs](regression-before-measurements.jsonl) · [Updated FFmpeg pairs](regression-after-measurements.jsonl)

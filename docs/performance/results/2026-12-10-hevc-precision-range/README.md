# HEVC component precisions from eight through sixteen bits

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Previous FATE comparison](../2026-12-10-hevc-fate-legacy/README.md)

HEVC retains the signalled bit depth of each component. Eight-bit samples
use byte planes. Higher precisions use unsigned native-endian words.
Fractional prediction uses wider working samples above twelve bits.
Monochrome output uses a single luma plane with the same precision contract.
[ITU-T H.265 §§7.4.3.2, 8.5.3.3](https://www.itu.int/rec/T-REC-H.265)

## Independent reconstruction

The ITU `TSUNEQBD_A_MAIN10_Technicolor_2` stream has eight 1024×768 frames
in 4:2:0 with 10-bit luma, 9-bit chroma and transform skip. The FATE file
and the file in the ITU archive have the same encoded checksum. Mediana and
HM 18.0 both produce the published YUV MD5 `1bed23df7253170eeb8efc3fd1b740a3`.
FFmpeg 6.1.1 rejects the unequal depths.

Four synthetic inter fixtures cover 9-, 11-, 13- and 15-bit samples. Each
input contains 17 pictures. All 68 reconstructions match both the HM
encoder's native reconstruction and an independent decode with HM 18.0.
[Fixture preparation](../../../../tests/Mediana.Codecs.Hevc.Tests/Data/README.md)

The CLI probes both depths of the mixed stream and generates a 1024×768
PNG. The monochrome fixture reports eleven-bit luma and generates a 96×80
PNG. [Encoded and reconstructed hashes and CLI checks](native-verification.jsonl)

## Corpora

All 49 ITU Range Extensions inputs were rerun on the same Native AOT build.
31 match FFmpeg frame by frame. The remaining 18 match HM and the published
ITU reconstructions. The broader FATE snapshot has 181 complete FFmpeg
matches and one additional complete match against HM and the ITU digest.
[Per-file ITU Range Extensions results](itu-coverage.jsonl) · [Per-file FATE results](fate-coverage.jsonl)

## Xiph source

The sustained High Throughput input uses the first 120 pictures of Xiph
Foreman CIF. FFmpeg 6.1.1 exports eight-bit 4:4:4. Each sample `X` is mapped
to `(X × 8191 + 127) / 255` by integer division and stored as a little-endian
word. HM 18.0 encodes with `cfg/encoder_intra_high_throughput_rext.cfg`, QP 26,
level 3.1, 352×288 pixels and 30 fps. Input, internal and output precision
are thirteen bits. Maximum profile constraints are 16 bits and 4:4:4.
CABAC bypass alignment and extended transform precision are enabled.
Mediana matches every native sample from both the encoder and decoder.
[Source video](https://media.xiph.org/video/derf/y4m/foreman_cif.y4m) · [Input hashes and commands](xiph-input.json)

## Paired complete decode

Three alternating fresh-process pairs compare .NET 11 Linux x64 Native AOT
at `d4be5d50` with the HM 18.0 high-bit-depth Release decoder. Both run on
logical CPUs 2 and 4 of an Intel Core i5-12450H, decode to EOF and write the
same native YUV layout. Every output byte matches in all pairs. Annex B
supplies no container timing. Values are medians.

| Input | Encoded bytes | Pictures | HM CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| ITU 4:2:0 luma 10, chroma 9 | 209,282 | 8 | 0.241 s / 0.249 s / 150.1 MB | 0.181 s / 0.181 s / 30.7 MB |
| HM 4:4:4 nine-bit inter | 9,126 | 17 | 37.3 ms / 37.6 ms / 18.4 MB | 15.0 ms / 13.9 ms / 15.1 MB |
| HM monochrome eleven-bit inter | 4,194 | 17 | 29.9 ms / 30.3 ms / 13.2 MB | 10.2 ms / 9.3 ms / 14.7 MB |
| HM 4:4:4 thirteen-bit inter | 9,127 | 17 | 36.5 ms / 36.9 ms / 18.2 MB | 14.4 ms / 13.4 ms / 14.8 MB |
| HM 4:4:4 fifteen-bit inter | 10,997 | 17 | 36.6 ms / 37.0 ms / 17.6 MB | 16.1 ms / 15.0 ms / 14.8 MB |
| Xiph Foreman 4:4:4 thirteen-bit High Throughput Intra | 1,060,055 | 120 | 0.931 s / 0.932 s / 26.0 MB | 1.150 s / 1.425 s / 18.1 MB |

The short synthetic clips include process startup. On Xiph Foreman, Mediana
uses 1.24× HM CPU and 70% of its peak RSS. Mediana elapsed time ranges from
1.132 to 1.453 s across the three repetitions.
[Measurements](measurements.jsonl) · [Output verification](validation.jsonl) ·
[Input hashes and commands](metadata.json) ·
[HM build and hash](../2026-12-10-hevc-high-throughput/hm-reference.json)

## Previously supported streams

Five alternating pairs compare `e9420463` and `d4be5d50`. All frame hashes
match. Median CPU time changes by less than 0.5% on each stream.

| FATE stream | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| Main 8 `DSLICE_B_HHI_5` | 1.222 s / 1.221 s / 49.3 MB | 1.217 s / 1.217 s / 48.9 MB |
| Main 4:2:2 10 `Main_422_10_A_RExt_Sony_1` | 2.424 s / 2.421 s / 92.4 MB | 2.428 s / 2.426 s / 92.4 MB |
| Unspecified profile `AMP_A_Samsung_6`, 2560×1600 | 4.227 s / 4.225 s / 87.6 MB | 4.210 s / 4.206 s / 88.1 MB |

[Measurements](control-measurements.jsonl) · [Frame verification](control-validation.jsonl) ·
[Input hashes and commands](control-metadata.json)

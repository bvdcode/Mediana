# HEVC Range Extensions decode

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md)

Mediana `0e5666f5` publishes eight- and ten-bit 4:2:2 and 4:4:4 planes, including
G/B/R for 4:4:4 RGB. It reads coding-unit chroma QP offsets, applies
cross-component residual prediction in 4:4:4 and honors the SPS switch for
intra-reference smoothing. The opening ITU 4:4:4 sequences exercise 578 nonzero
cross-component scales at eight bits and 1,283 at ten bits.
[H.265 §7.3.8.12, §7.3.8.15 and §8.6.6](https://www.itu.int/rec/T-REC-H.265)

## Paired complete decode

Three alternating fresh-process pairs use .NET 11 Linux x64 Native AOT and
FFmpeg 6.1.1 on logical CPUs 2 and 4 of an Intel Core i5-12450H. FFmpeg uses
two decoder threads, one rawvideo thread and unaligned conformance cropping.
All visible frame sizes and SHA-256 hashes match. MP4 presentation times and
durations also match. Annex B streams have no container clocks.

| Input | Encoded bytes | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| FATE `Main_422_10_A_RExt_Sony_1` | 4,072,670 | 24 | 1.399 s / 0.879 s / 210.8 MB | 2.449 s / 2.446 s / 84.4 MB |
| ITU `Main_422_10_A_RExt_Sony_2` | 1,943,569 | 9 | 0.657 s / 0.537 s / 188.8 MB | 1.044 s / 1.043 s / 80.0 MB |
| ITU `GENERAL_8b_444_RExt_Sony_2`, opening sequence | 37,027 | 2 | 0.060 s / 0.060 s / 73.9 MB | 0.036 s / 0.036 s / 19.1 MB |
| ITU `GENERAL_10b_444_RExt_Sony_2`, opening sequence | 85,159 | 2 | 0.068 s / 0.068 s / 74.6 MB | 0.044 s / 0.044 s / 19.9 MB |
| Xiph Crowd Run 720p50 4:4:4 10-bit MP4 | 3,625,087 | 120 | 2.925 s / 2.006 s / 164.9 MB | 4.044 s / 4.036 s / 70.0 MB |

The ITU 4:4:4 inputs end immediately before the second VPS in each named
archive member. The complete GENERAL streams also signal additional
Range Extensions tools. The sustained workload scales the first 120 pictures
of Xiph `crowd_run_1080p50.y4m` with bicubic scaling to 1280×720 and uses
FFmpeg 6.1.1/libx265 `veryfast`, CRF 24, `yuv444p10le`, GOP 60,
`pools=none:frame-threads=1:keyint=60:min-keyint=60:scenecut=0` and `hvc1`.

The `4b6c36fa` baseline rejects all five new workloads at configuration
validation. The ordinary `DSLICE_B_HHI_5` 4:2:0 regression yields the same 50
native hashes in the two builds. Before and after, Mediana uses 1.212 s and
1.221 s CPU, 1.215 s and 1.220 s elapsed, and 49.2 MB and 49.0 MB peak RSS.

[Measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Inputs and commands](metadata.json) · [Baseline input verification](baseline-validation.jsonl) ·
[4:2:0 before](regression-before-measurements.jsonl) · [4:2:0 after](regression-after-measurements.jsonl) ·
[4:2:0 baseline verification](regression-before-validation.jsonl) · [4:2:0 revised verification](regression-after-validation.jsonl)

## Corpus coverage

Across all 188 FATE HEVC inputs, **158 files and 8,746 pictures** match FFmpeg.
Three new matches are `IPCM_A_RExt_NEC`, `Main_422_10_A_RExt_Sony_1` and
`Main_422_10_B_RExt_Sony_1`, with 1, 24 and 17 pictures. The other 185 files
retain their preceding outcomes. In total, Mediana stops on 28 files that
FFmpeg decodes and both decoders stop on two.
[FATE comparison](fate-coverage.jsonl)

Independent YUV MD5 digests also match the complete ITU
`GENERAL_10b_422_RExt_Sony_1` (`ea5dfb01c95bffb169cd78e549bd39ab`) and
`IPCM_A_RExt_NEC_2` (`8d4eb18812338f9f475035b8da27e74a`) streams.

Of the 49 complete ITU RExt streams, seven match FFmpeg across 18 pictures,
up from two streams in the baseline. Mediana stops on 34 files that FFmpeg
completes, and both decoders stop on eight. The Mediana-only failures cover
additional range-extension tools (12), component bit depths (12), high
throughput profile 5 (9) and monochrome output (1).
[ITU comparison and archive members](itu-coverage.jsonl)

[Subsequent full-stream RExt coverage with transform skip, RDPCM and persistent Rice decoding](../2026-12-10-hevc-rext-residual/README.md)

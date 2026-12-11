# HEVC dependent slice segments

[HEVC decoding](../../../hevc-decoding.md) · [Video comparisons](../../video.md#hevc-decode-itu-dependent-main-wpp)

Before `38f31442`, Mediana rejected dependent slice segment headers. The
decoder now inherits the independent header and uses the slice's prediction
and filter region across segment boundaries. A segment inside a tile row
continues the adaptive CABAC contexts and the QP predictor with a new
arithmetic engine. Tile starts initialize both states, and WPP row starts
use the available context snapshot and reset the QP predictor.
[ITU-T H.265, sections 7.4.7.1, 8.6.1 and 9.3.2.1](https://www.itu.int/rec/T-REC-H.265)

## Coverage and input preparation

The [ITU HEVC v1 corpus](https://www.itu.int/wftp3/av-arch/jctvc-site/bitstream_exchange/draft_conformance/HEVC_v1/)
provides `DSLICE_{A,B,C}_HHI_5` and the Ericsson WPP test family. The FATE
`hevc/tile_row_order_dslice.hevc` input exercises Main 10 coding order with
tiles. Use the [25 Hz MP4 remux procedure](../2026-12-06-hevc-itu/README.md#input-preparation)
to preserve native sample data and determine the synthetic timestamps. FFmpeg
produces the same native MD5 before and after remuxing on the six timed
inputs. The runner metadata pins the MP4 hashes and decoder commands.

| Input | Pictures | Native YUV MD5 | Reference |
| --- | ---: | --- | --- |
| `WPP_D_ericsson_MAIN_2` | 48 | `f710612103f386c415be3e6300693451` | ITU |
| `WPP_D_ericsson_MAIN10_2` | 48 | `dde9aa65b78a8ca5602d834f234655d4` | ITU |
| `DSLICE_A_HHI_5` | 50 | `c7caf3164b0a316549ac7244f66f1294` | ITU |
| `DSLICE_B_HHI_5` | 50 | `2e072130f116a4d0f7fc69fa76cfcdfb` | ITU |
| `DSLICE_C_HHI_5` | 50 | `505a47c5ce4bc66ef5661aeb778b0f1f` | ITU |
| `tile_row_order_dslice` | 16 | `81d2456d610631f40be1502dcbfbcbbe` | FFmpeg |

Mediana and FFmpeg also match all 480 pictures and the official digests of
the other ten Ericsson WPP vectors. This completes the twelve-vector
Main/Main 10 group. [Supplemental native sample checks](wpp-coverage.jsonl)

## Paired decode

Three alternating fresh-process pairs use logical CPUs 2 and 4 on an Intel
Core i5-12450H with Ubuntu 24.04 x64. Mediana `38f31442` uses .NET 11 Native
AOT. FFmpeg 6.1.1 uses two HEVC decoder threads and one output thread. Both
decode the complete MP4 from a warm filesystem cache and write native frame
SHA-256 checksums to temporary files on NVMe. The pair checker compares every
picture, presentation timestamp and duration.

The 262 picture hashes, presentation timestamps and durations match in every
pair. Values are medians with ranges.

| Input | FFmpeg CPU / elapsed / RSS (ms / ms / MB) | Mediana CPU / elapsed / RSS (ms / ms / MB) |
| --- | ---: | ---: |
| WPP D Main, 64×240 | 52.2 (51.6–54.6) / 50.7 (49.2–54.4) / 73.5 (73.2–73.6) | 36.4 (36.3–39.8) / 36.4 (33.8–36.6) / 19.1 (18.9–19.1) |
| WPP D Main 10, 64×240 | 56.9 (55.8–65.7) / 53.7 (51.7–61.5) / 73.8 (73.2–74.4) | 37.7 (37.7–40.3) / 35.8 (35.4–38.5) / 19.3 (19.3–19.4) |
| DSLICE A, 1080p | 768.9 (766.6–817.2) / 516.4 (502.8–556.8) / 137.5 (136.9–137.6) | 2133.3 (2125.5–2144.9) / 2141.2 (2122.4–2144.9) / 48.8 (46.4–48.8) |
| DSLICE B with WPP, 1080p | 781.8 (776.8–801.0) / 536.8 (506.3–536.8) / 137.2 (136.9–137.9) | 2156.1 (2153.4–2165.5) / 2151.1 (2150.2–2163.7) / 49.7 (46.1–49.9) |
| DSLICE C with tiles, 1080p | 787.9 (780.1–803.9) / 575.6 (528.8–581.2) / 137.4 (137.2–137.5) | 2153.4 (2121.5–2162.9) / 2150.2 (2120.9–2160.1) / 52.4 (49.4–52.6) |
| FATE tile row order, Main 10 | 77.4 (76.3–77.7) / 75.0 (73.9–76.3) / 81.1 (80.7–81.1) | 44.9 (44.5–45.1) / 46.3 (43.2–47.4) / 20.4 (20.3–20.7) |

The 1080p vectors take 3.7–4.1× the elapsed time and 2.7–2.8× the CPU
time of FFmpeg at 35–38% of its peak RSS. The smaller streams include
process startup and show lower complete-operation time for Mediana.

[Process measurements](measurements.jsonl) · [Picture verification](validation.jsonl) ·
[Input hashes and commands](metadata.json)

## Ordinary Main 10 regression

Five alternating pairs compare `1b312012` and `38f31442` on the 90-picture
`INITQP_B_Main10_Sony_1` MP4 using the same setup. All pictures and clocks
match. The elapsed-time median increases by 1.5% and the ranges overlap.
The earlier executable SHA-256 is
`4cbb1bcf25b1d925c1e5e74ab217cf807f580fdbcdf2b9198b125e5abbeed39d`.

| Mediana revision | CPU / elapsed / RSS (ms / ms / MB) |
| --- | ---: |
| `1b312012` | 431.2 (425.6–432.3) / 425.6 (421.8–429.3) / 21.5 (21.5–21.6) |
| `38f31442` | 436.2 (428.5–455.5) / 432.0 (425.0–450.5) / 21.5 (21.1–21.5) |

[Process measurements](regression-measurements.jsonl) ·
[Picture verification](regression-validation.jsonl) ·
[Input hashes and commands](regression-metadata.json)

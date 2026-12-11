# HEVC Main 10 PCM conformance

[HEVC decoding](../../../hevc-decoding.md) · [Video comparisons](../../video.md#hevc-decode-itu-main10-pcm)

The ITU Main 10 vector `DBLK_A_MAIN10_VIXS_4` contains eight 176×144
4:2:0 pictures. Mediana `841611c6` rejects the PCM flag in its sequence
parameter set. Mediana `1b312012` reads PCM samples into the reconstructed
planes, restarts the arithmetic engine with the existing CABAC contexts and
respects the signalled loop filter setting. [H.265](https://www.itu.int/rec/T-REC-H.265)

The original `DBLK_A_MAIN10_VIXS_4.bit` has SHA-256
`3a9089207bedddb0c8db28b410441e37d4cff5dd8301cb8ba7d2f75036e2d50c`.
The benchmark uses the [ITU remux procedure](../2026-12-06-hevc-itu/README.md#input-preparation)
with synthetic 25 Hz timestamps. The resulting 101,500-byte MP4 has SHA-256
`3917c168292d570a4a7b3534385518b6669152c266ae9e37653fa8d93d911913`.
FFmpeg on the original and remuxed inputs and Mediana on the remuxed input
produce 608,256 native sample bytes with the ITU YUV MD5
`c4594956bb9e8303f1662f9eb1bcdf50`.

## Paired decode

Five alternating fresh-process pairs use logical CPUs 2 and 4 on an Intel
Core i5-12450H with Ubuntu 24.04 x64. Mediana uses .NET 11 Native AOT.
FFmpeg 6.1.1 uses two HEVC decoder threads and one output thread. Both decode
the complete MP4 and write native frame SHA-256 checksums on NVMe. All eight
checksums, presentation timestamps and durations match in every pair.

| Decoder | CPU (ms) | Elapsed (ms) | Peak RSS (MB) |
| --- | ---: | ---: | ---: |
| FFmpeg 6.1.1 | 59.5 (56.2–60.7) | 59.4 (57.5–62.5) | 74.0 (73.5–74.3) |
| Mediana | 36.8 (34.7–41.3) | 36.1 (34.4–40.8) | 19.3 (19.3–19.4) |

Values are medians with ranges. This short vector includes startup time.

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Input hashes and commands](metadata.json)

## Ordinary Main 10 regression

Five alternating pairs compare `841611c6` and `1b312012` using the complete
90-picture `INITQP_B_Main10_Sony_1` MP4 with the same process setup. Both
revisions produce identical picture checksums and timing. CPU, elapsed and
RSS ranges overlap. The earlier executable SHA-256 is
`c7c02ffa859b55601ad756bc0e75052eb844d4d4db1884986b2a5802ba742d26`.

| Mediana revision | CPU (ms) | Elapsed (ms) | Peak RSS (MB) |
| --- | ---: | ---: | ---: |
| `841611c6` | 477.6 (459.8–613.5) | 478.6 (456.6–613.8) | 21.5 (21.0–22.0) |
| `1b312012` | 469.9 (449.8–492.6) | 470.6 (448.1–488.0) | 21.6 (21.4–21.9) |

[Process measurements](regression-measurements.jsonl) ·
[Frame verification](regression-validation.jsonl) ·
[Input hashes and commands](regression-metadata.json)

# HEVC display order and sequence boundaries

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Earlier FATE inventory](../2026-12-10-hevc-fate/README.md)

`69ac5592` makes room for the current picture by applying the reference set
and advancing display order against the combined count of reference and
pending output pictures. A picture with both roles occupies one slot. On
`BUMPING_A_ericsson_1`, output increases from 42 to the 49 pictures specified
by ITU and matches its native YUV MD5 `64f213eb1cf45614f0eeb50fd1b725bf`.
[H.265 Annex C.5.2](https://www.itu.int/rec/T-REC-H.265)

`4b6c36fa` reads end-of-sequence and end-of-bitstream NAL units with empty
RBSPs. Output still pending at an end-of-sequence marker waits for the next
IRAP. A CRA starting the next sequence suppresses that pending output.
An end-of-bitstream marker or physical end of input drains the queue.
[H.265 §7.4.3.6–7 and Annex C.5.2.2](https://www.itu.int/rec/T-REC-H.265)

## Paired complete decode

Three alternating fresh-process pairs use .NET 11 Linux x64 Native AOT and
FFmpeg 6.1.1 on logical CPUs 2 and 4 of an Intel Core i5-12450H. The first
two rows use `69ac5592` and the sequence marker rows use `4b6c36fa`. FFmpeg uses
two decoder threads and one raw output thread with unaligned cropping enabled.
Both commands read the full input and write native frame SHA-256 checksums.
All picture sizes and checksums match. Annex B does not supply container clocks.

| Input | Byte size | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| `BUMPING_A_ericsson_1` | 527,550 | 49 | 0.164 s / 0.143 s / 105.6 MB | 0.285 s / 0.283 s / 20.8 MB |
| `DSLICE_B_HHI_5` | 379,617 | 50 | 0.785 s / 0.582 s / 137.6 MB | 1.230 s / 1.244 s / 49.0 MB |
| `RAP_B_Bossen_1` | 120,616 | 80 | 0.125 s / 0.105 s / 93.1 MB | 0.142 s / 0.143 s / 21.0 MB |
| `NoOutPrior_A_Qualcomm_1` | 139,771 | 40 | 0.173 s / 0.128 s / 85.0 MB | 0.239 s / 0.238 s / 25.3 MB |
| `DELTAQP_A_BRCM_4` | 9,487,729 | 96 | 1.720 s / 1.013 s / 138.8 MB | 3.299 s / 3.291 s / 49.3 MB |

`f168f172` decodes the 42 BUMPING pictures in 0.279 s CPU and 0.278 s elapsed
with 20.8 MB peak RSS. On identical `DSLICE_B_HHI_5` output before and after
the buffer change, CPU is 1.228 s and 1.230 s, elapsed time is 1.226 s and
1.244 s, and peak RSS is 48.8 MB and 49.0 MB.

The sequence boundary runs also match the ITU YUV MD5 digests for
`NoOutPrior_A_Qualcomm_1` (`1c5f20a08ab8dfa0f44d9a0ca23d174d`) and
`DELTAQP_A_BRCM_4` (`1ceef83183197fd1f21472c17b53cbff`).

[Measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Bumping commands](bumping-metadata.json) · [Sequence boundary commands](markers-metadata.json) ·
[Baseline measurements](baseline-measurements.jsonl) ·
[Baseline frame verification](baseline-validation.jsonl) · [Baseline commands](baseline-metadata.json)

## FATE coverage

All 188 inputs were rechecked with the same pixel format, cropping and native
sample validation used in the preceding inventory.

| Outcome | `f168f172` | `69ac5592` | `4b6c36fa` |
| --- | ---: | ---: | ---: |
| All native frames equal | 151 | 152 | 155 |
| Only Mediana stops | 34 | 34 | 31 |
| Both stop | 2 | 2 | 2 |
| Both complete with different output | 1 | 0 | 0 |

The 155 matching files contain 8,704 pictures. Fourteen Mediana-only failures
declare reserved profile 0 and all set its compatibility flag. Four of those
also set the Main 10 compatibility flag. Other failures report sequence
extensions (6), range-extension tools (5), sample bit depths (4), profile 5
(1) and a PCM block size below the minimum coding block size (1).
[H.265 §7.4.4 and Annex A](https://www.itu.int/rec/T-REC-H.265)

[Per-input hashes, output counts and diagnostics](coverage.jsonl)

[FATE recheck with 4:2:2 and ITU Range Extensions coverage](../2026-12-10-hevc-rext/README.md)

# HEVC temporal references and FATE coverage

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md)

An HEVC sub-layer non-reference picture can supply inter prediction to a
higher temporal layer. Mediana `f168f172` retains each reconstructed picture
until a subsequent reference picture set releases it. Earlier Mediana discarded
these pictures at reconstruction and stopped on a missing short-term reference
in the four Vidyo inputs and both Ericsson NAL-type inputs.
[H.265 §3.162 and §8.1](https://www.itu.int/rec/T-REC-H.265)

## Paired complete decode

Three alternating fresh-process pairs use .NET 11 Linux x64 Native AOT and
FFmpeg 6.1.1 on logical CPUs 2 and 4 of an Intel Core i5-12450H. The decoder
in FFmpeg uses two threads and the raw output uses one. Both commands read the
complete encoded input and write native picture SHA-256 checksums. All checksums
match in display order. Annex B does not provide container timestamps.

| Input | Encoded bytes | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| `VPSID_A_VIDYO_2.bit` | 22,787 | 33 | 0.080 s / 0.077 s / 87.3 MB | 0.045 s / 0.044 s / 19.7 MB |
| `SLPPLP_A_VIDYO_2.bit` | 22,822 | 33 | 0.070 s / 0.064 s / 74.3 MB | 0.045 s / 0.045 s / 19.9 MB |
| `DSLICE_B_HHI_5.bit` | 379,617 | 50 | 0.783 s / 0.536 s / 137.5 MB | 1.239 s / 1.239 s / 52.0 MB |

Each Vidyo stream produces 4,942,080 native bytes and matches the published
ITU YUV MD5 `99e13916ede2bc9b77718787579104a9`. The 1080p `DSLICE_B_HHI_5`
regression has identical output before and after. Earlier Mediana `c182d980`
used 1.221 s CPU, 1.220 s elapsed and 49.0 MB peak RSS on that input.

[Measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Inputs and commands](metadata.json) · [Baseline measurements](baseline-measurements.jsonl) ·
[Baseline verification](baseline-validation.jsonl) · [Baseline commands](baseline-metadata.json)

## FATE inventory

The inventory contains all 188 files in the FATE HEVC conformance snapshot.
Each complete decode compares the ordered visible picture sizes and SHA-256
hashes. FFmpeg uses the native pixel format reported by `ffprobe`, two decoder
threads, one rawvideo thread, `-xerror` and `-fps_mode passthrough`. The final
comparison uses `-flags +unaligned` so the crop starts at the coded left offset.
[FATE inputs](https://fate-suite.ffmpeg.org/hevc-conformance/)

| Outcome | `c182d980` | `f168f172` |
| --- | ---: | ---: |
| All native frames equal | 144 | 151 |
| Only Mediana stops | 40 | 34 |
| Both stop | 2 | 2 |
| Both complete with different output | 2 | 1 |

The 151 matching files contain 8,439 pictures. The reference lifetime change
recovers the four Vidyo and two Ericsson NAL-type files. The updated FFmpeg
crop comparison resolves `CONFWIN_A_Sony_1` on both builds. Its 60 pictures
match the ITU YUV MD5 `a3ce3f936ff69ff1ec2621a622dd37ac`.

The remaining Mediana-only failures cover profile declarations (15), sequence
extensions (6), range-extension tools (5), sample bit depths (4), truncated
bitstream diagnostics (3) and a PCM block-size diagnostic (1). In
`BUMPING_A_ericsson_1`, Mediana outputs 42 pictures. FFmpeg outputs the 49
specified by ITU and matches its YUV MD5 `64f213eb1cf45614f0eeb50fd1b725bf`.

[Input hashes, frame counts and diagnostics for both revisions](coverage.jsonl)

[Subsequent FATE coverage, including the picture output and sequence boundary fixes](../2026-12-10-hevc-sequence-boundaries/README.md)

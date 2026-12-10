# Argon AV1 low-overhead and profile-switching coverage

[AV1 reports](../../reports-av1.md) · [Earlier Argon coverage](../2026-12-09-av1-argon-core/README.md)

The complete low-overhead groups and the profile-switching group pass on
the original Argon 2.1.1 streams. Mediana and AOMedia `aomdec` 3.8.2 reached
the end of every stream, emitted the same number of shown pictures and
matched the packaged native YUV MD5 on every input.

| Archive group | Framing | Inputs | Matching pictures |
| --- | --- | ---: | ---: |
| `profile0_not_annexb` | Low-overhead OBU | 15 | 110 |
| `profile1_not_annexb` | Low-overhead OBU | 14 | 113 |
| `profile2_not_annexb` | Low-overhead OBU | 8 | 82 |
| `profile_switching` | Annex B | 7 | 76 |
| Total | | 44 | 381 |

These runs use Linux x64 .NET 11 Native AOT at decoder revision `c1b4f570`.
Mediana selects operating point zero and emits every shown spatial layer.
`aomdec` uses one thread and `--all-layers`. A single MD5 covers all visible
sample bytes in display order. Three comparison controls cover low-overhead
and Annex B framing and confirm that the digest equals the MD5 of the
existing native YUV output. The three per-picture SHA-256 outputs also
match the earlier benchmark executable byte for byte.

The [Argon archive](https://aomedia.org/av1-video-decoder-verification-tool/)
has SHA-256
`33ff3d2ca3c53706c00a49c7c752dcedf431a8e771d369a45351c15198a4c242`.
Reproduce the runs with [the corpus runner](../../../../benchmarks/Mediana.MediaComparison/README.md)
using the groups in the table and `--reference all`.

[Low-overhead checks](low-overhead.jsonl) · [Run metadata](low-overhead.metadata.json) ·
[Profile-switching checks](switching.jsonl) · [Run metadata](switching.metadata.json)

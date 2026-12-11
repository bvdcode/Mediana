# Legacy HEVC parameter declarations on FATE

[HEVC decoding](../../../hevc-decoding.md) · [Video reports](../../reports-video.md) ·
[Previous FATE coverage](../2026-12-10-hevc-wide/README.md)

Compatible validation accepts profile 0 for single-layer HEVC and reports
the profile as unspecified. The decoder uses the signalled syntax and retains
its existing checks for tools it can reconstruct. A compatible reader also
handles a PCM minimum below the smallest coding block and caps an excessive
transform skip limit at the largest sequence transform block. Each recovery
produces a diagnostic. Strict validation rejects these declarations.

The SPS and PPS readers ignore reserved extension data as required by H.265.
They validate the trailing stop bit and keep explicit handling for extensions
that define additional coding syntax. [ITU-T H.265 §§7.4.3.2, 7.4.3.3, 7.4.4](https://www.itu.int/rec/T-REC-H.265)

## Complete FATE inventory

| Outcome | Earlier wide-precision run | Current `f5872f30` |
| --- | ---: | ---: |
| All visible frame hashes match | 164 | 181 |
| Mediana stops and FFmpeg completes | 22 | 5 |
| Both decoders stop | 2 | 2 |

The 17 recovered streams add 495 matching pictures, for a total of 9,278.
The four remaining `MVHEVCS` inputs contain coded pictures in two layers.
FFmpeg 6.1.1 produces the base-layer pictures. `PS_A_VIDYO_3` sets
multilayer, 3D and screen-content extension flags in the PPS. `EXT_A_ericsson_3`
fails FFmpeg SPS parsing, and `TSUNEQBD_A_MAIN10_Technicolor_2` uses 10-bit
luma and 9-bit chroma. [Per-input hashes and diagnostics](fate-coverage.jsonl)

[Subsequent full corpus verification with 10/9-bit decoding](../2026-12-10-hevc-precision-range/README.md)

The CLI probe reports `Unspecified` for `TMVP_A_MS_2.bit`. Both probe and
PNG creation report the declaration warning. The preview is 416×240.
[CLI verification](cli-preview.json)

## Paired complete decode

Three alternating fresh-process pairs compare Linux x64 .NET 11 Native AOT
with FFmpeg 6.1.1 on logical CPUs 2 and 4 of an Intel Core i5-12450H.
FFmpeg uses two decoder threads and one rawvideo output thread. Both sides
read each input to EOF and write native picture SHA-256 checksums. All 145
pictures match in display order in every repetition. Annex B supplies no
presentation timestamps or durations. Values are medians.

| FATE stream | Visible dimensions | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: | ---: |
| `AMP_A_Samsung_6` | 2560×1600 | 60 | 2.011 s / 1.278 s / 198.9 MB | 4.244 s / 4.241 s / 81.7 MB |
| `ENTP_B_LG_2` | 832×480 | 50 | 0.188 s / 0.149 s / 79.9 MB | 0.269 s / 0.268 s / 25.8 MB |
| `DBLK_A_MAIN10_VIXS_2` | 176×144 | 8 | 0.060 s / 0.060 s / 74.3 MB | 0.031 s / 0.031 s / 19.3 MB |
| `PS_B_VIDYO_3` | 416×240 | 25 | 0.064 s / 0.065 s / 76.0 MB | 0.036 s / 0.036 s / 19.9 MB |
| `PERSIST_RPARAM_A_RExt_Sony_1` | 400×384 | 2 | 0.112 s / 0.108 s / 83.3 MB | 0.099 s / 0.100 s / 23.3 MB |

`AMP_A_Samsung_6` uses 2.11× FFmpeg CPU, 3.32× its elapsed time and 41% of
its peak RSS. The shorter inputs include process startup.
[Measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Commands and input hashes](metadata.json)

## Previously supported streams

Five alternating before-and-after pairs retain every native frame hash.
Median CPU time changes by less than 0.1% on both controls.

| FATE stream | `ded21019` CPU / elapsed / peak RSS | `f5872f30` CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| `DSLICE_B_HHI_5.bit`, Main 8 | 1.213 s / 1.213 s / 49.0 MB | 1.214 s / 1.212 s / 49.0 MB |
| `Main_422_10_A_RExt_Sony_1.bin` | 2.447 s / 2.443 s / 92.3 MB | 2.449 s / 2.446 s / 91.9 MB |

[Measurements](control-measurements.jsonl) · [Frame verification](control-validation.jsonl) ·
[Commands and input hashes](control-metadata.json)

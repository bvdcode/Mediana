# H.264 Annex B decoding on ITU AVC vectors

The elementary streams come from the ITU [AVCv1 collection](https://www.itu.int/wftp3/av-arch/jvt-site/draft_conformance/AVCv1/)
and [Fidelity Range Extensions collection](https://www.itu.int/wftp3/av-arch/jvt-site/draft_conformance/FRExt/).
[ITU-T H.264.1](https://www.itu.int/rec/T-REC-H.264.1-201602-I/en)
describes the AVC conformance tests. The selected input members are read as
original Annex B bytes with no wrapping or encoding.

Mediana's forward-only elementary reader recognizes the opening SPS, publishes
it through the regular stream configuration, and passes bounded byte fragments
to the common AVC access-unit assembler. Decoder output uses picture order
without synthesized container timestamps or durations. The comparison aligns
visible pictures by ordinal and verifies native sample bytes. Timing fields
are marked unknown.

## Repeated comparisons

Mediana `dbf8f0d1` uses .NET 11 Native AOT on Linux x64. The reference is
FFmpeg 6.1.1. Each case runs five alternating fresh-process pairs on logical
CPUs 2 and 4 of the Intel Core i5-12450H with RAM-backed inputs and outputs.
The measured command opens, decodes and hashes the complete input.

FFmpeg uses two decoder threads and one output thread except for
`HCAFF1_HHI.264`, which uses one decoder thread. With two decoder threads,
FFmpeg 6.1.1 reported a corrupt frame and wrote five of ten pictures even
with `-xerror`. The one-thread reference, Mediana and the archive's YUV
produce the same ten-picture digest. [Official reference comparison](official-reference.jsonl)

All 654 visible native frames match the reference. Nine archives
also contain reconstructed YUV, and Mediana's visible samples match all nine
packaged digests. The 358-picture High 10 stream has encoder statistics
and no packaged reconstructed YUV.

| Bitstream | Coding | Input bytes | Pictures | FFmpeg CPU (ms) | Mediana CPU (ms) | Packaged YUV matched |
| --- | --- | ---: | ---: | ---: | ---: | --- |
| `AUD_MW_E.264` | Constrained Baseline with access-unit delimiters | 54,828 | 100 | 54.8 | 24.9 | yes |
| `BA3_SVA_C.264` | Extended profile | 10,611 | 33 | 40.7 | 13.6 | yes |
| `BA_MW_D.264` | Constrained Baseline | 55,885 | 100 | 54.4 | 30.8 | yes |
| `CABA2_SVA_B.264` | Main with CABAC | 8,555 | 17 | 37.9 | 12.0 | yes |
| `WB_10bit_QP21_1920x1088.264` | 1920×1088 High 10 4:2:0 | 33,545,808 | 358 | 8,707.1 | 18,715.8 | absent |
| `FREXT01_JVC_D.264` | High profile | 53,343 | 16 | 52.1 | 73.3 | yes |
| `FREXT1_TANDBERG_A.264` | High 4:2:2, 8-bit | 58,281 | 5 | 41.3 | 14.5 | yes |
| `HCAFF1_HHI.264` | High with separate field pictures | 19,850 | 10 | 45.5 | 22.9 | yes |
| `HCAMFF1_HHI.264` | High with MBAFF | 19,978 | 10 | 45.8 | 49.0 | yes |
| `Hi422FR15_SONY_B.264` | High 4:2:2, 10-bit | 4,427 | 5 | 43.5 | 18.4 | yes |

[Process measurements](measurements.jsonl) · [Frame verification](validation.jsonl) ·
[Input SHA-256 and exact commands](metadata.json)

The 24 fps High 10 stream takes 18.68 s elapsed and 18.72 CPU seconds in
Mediana, compared with 6.38 s elapsed and 8.71 CPU seconds in FFmpeg.
Median peak resident memory is 90.3 MB in Mediana and 156.7 MB in FFmpeg.
The short vectors include fresh-process startup.

## AVCv1 and FRExt inventory

The two directories contain 201 extracted elementary streams. The inventory
uses one full decode attempt per implementation, with FFmpeg on one decoder
thread. Of the 201 streams, Mediana decoded 189 to EOF and rejected 12.
On 188 streams, all 18,858 visible picture hashes match. The rejected
streams exercise slice groups (3), non-existing references after frame
number gaps (3), SP/SI slices (2), monochrome coding (3), and a sequence
parameter set extension NAL (1). One of the slice-group vectors had no
FFmpeg probe result with a declared pixel format and was tried separately.

The FFmpeg reference for `CVFC1_Sony_C` requires `-flags +unaligned` to
preserve the native 300 × 168 crop. The complete 50-picture decode then
matches Mediana and the archive's `CVFC1_Sony_C_nogray.yuv`.

`CAMACI3_Sony_C` was the sole sample mismatch in this run. FFmpeg and
the packaged YUV matched on all 17 pictures. Mediana's luma matched on
all 17, with chroma differences on 13. The following
[MBAFF chroma DC comparison](../2026-12-06-avc-mbaff-chroma-dc/README.md)
records the fix and the complete inventory recheck.

The [monochrome comparison](../2026-12-10-avc-monochrome/README.md) verifies
all three monochrome inputs and rechecks the 189 previously matching streams.
The [frame number gap comparison](../2026-12-10-avc-frame-number-gaps/README.md)
verifies the three original TANDBERG inputs across all picture order count types.
The [slice group comparison](../2026-12-10-avc-fmo/README.md) verifies the three
original FMO inputs against JM and their packaged YUV. These follow-up checks
are included in the [SP and SI report](../2026-12-10-avc-switching/README.md).
It verifies 200 of the 201 input streams on one build, including the original
SP streams against JM. The [auxiliary alpha report](../2026-12-10-avc-alpha/README.md)
verifies the final original input and rechecks the previous 200 on the same build.

[Inventory by archive member](inventory.jsonl)

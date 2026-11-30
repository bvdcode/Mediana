# AVC diagnostic fixtures

The eight-frame MP4 files share a 96×64 `testsrc2` source. FFmpeg decodes
each to completion with `-xerror`. The scaling-list tests compare the SHA-256
of all visible planes in display order using FFmpeg's native pixel format:
`yuv420p`, `yuv422p10le` or `yuv444p`.

```sh
encode() {
  ffmpeg -f lavfi -i testsrc2=size=96x64:rate=8:duration=1 -an \
    -c:v libx264 -threads 1 -pix_fmt yuv420p "$@"
}
encode -qp 18 -x264-params cqm=flat avc-diagnostics-flat.mp4
encode -qp 18 -x264-params cqm=jvt avc-diagnostics-jvt.mp4
encode -qp 0 avc-diagnostics-bypass.mp4
```

The sequence-matrix case is derived from the flat control. In the SPS RBSP,
set bit 31 (`seq_scaling_matrix_present_flag`, zero-based) and insert eight
zero-valued `seq_scaling_list_present_flag` bits immediately after it. Apply
emulation prevention again and update the avcC SPS length and containing MP4
box sizes. The SPS has sequence scaling enabled, while the PPS flag remains
zero. `trace_headers` confirms the independent SPS and PPS flags.

The custom matrix fixtures use `-qp 18 -x264-params cqmfile=matrices.txt:bframes=2`.
In the x264 matrix file, each entry at position `(x, y)` is
`base + (3*x + 2*y) % 22`. The bases are:

| Matrix | Intra | Inter |
| --- | ---: | ---: |
| 4×4 luma | 11 | 12 |
| 4×4 Cb | 15 | 19 |
| 4×4 Cr | 18 | 25 |
| 8×8 luma | 11 | 13 |
| 8×8 Cb | 16 | 17 |
| 8×8 Cr | 20 | 26 |

`custom-high422` uses `-pix_fmt yuv422p10le` and `cabac=0`.
`custom-high444` uses `-pix_fmt yuv444p` and CABAC. `custom-mbaff` uses
`-flags +ildct+ilme`, `tff=1` and removes the SEI NAL units with
`-bsf:v filter_units=remove_types=6` to exercise field reconstruction.
For `combined-matrices`,
encode the 4:2:0 CABAC version and move PPS lists 0, 3, 6 and 7 into the SPS.
Leave lists 1 and 4 in the PPS and keep the other list flags zero. The
effective matrices therefore combine SPS inheritance, PPS overrides and
inheritance within the PPS. Rewrite the parameter sets and avcC box lengths
after changing the RBSP syntax. This produces the same reference pixels as
the original file with all custom lists in the PPS.

Malformed-input tests change one field or byte sequence of the flat MP4 in
memory. They cover out-of-range SPS chroma format, missing and invalid SPS
emulation prevention bytes, and the required reserved bits of avcC.

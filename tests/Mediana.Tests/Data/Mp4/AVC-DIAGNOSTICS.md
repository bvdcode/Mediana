# AVC diagnostic fixtures

The four eight-frame MP4 files share a 96×64 `testsrc2` source. The FFmpeg
decoder decodes each to completion with `-xerror`. The flat control tests
the exact first picture against the SHA-256 of tightly packed YUV420P.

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

Malformed-input tests change one field or byte sequence of the flat MP4 in
memory. They cover out-of-range SPS chroma format, missing and invalid SPS
emulation prevention bytes, and the required reserved bits of avcC.

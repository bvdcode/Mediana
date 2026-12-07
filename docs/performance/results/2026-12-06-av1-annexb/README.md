# AV1 Annex B reading and decoding

[AV1 decoding comparisons](../../video-av1.md) ·
[Container and packet framing comparisons](../../containers.md)

`Mediana.Containers.Av1` reads AV1 Annex B from a forward-only source. Each
packet is a complete temporal unit. Frame-unit and OBU lengths are validated,
and OBUs without internal sizes are normalized in the same buffer. The
decoder takes the opening sequence header and preserves native output. Raw
Annex B has no container timestamps or durations. [AV1 specification, Annex B](https://aomediacodec.github.io/av1-spec/#annex-b-length-delimited-bitstream-format)

## Argon native output

All 24 selected streams from `profile0_core` in the
[Argon 2.1.1 archive](https://aomedia.org/av1-video-decoder-verification-tool/)
match the packaged YUV MD5 directly. The selection covers the smallest 24
streams in the group by uncompressed size, with 102 output pictures in
total. This includes the Main 10 segmentation and super-resolution case
`test60.obu`. [Per-stream native output](argon-verification.jsonl)

FFmpeg 6.1.1 with libaom matches all 93 pictures across 23 streams when
automatic scaling is disabled. It converts `test1357_9975.obu` to a single
output pixel format in the rawvideo command. Mediana preserves the change
from 10-bit to 8-bit in that nine-picture stream and matches the packaged YUV
MD5. Both forms are decoded from the original Annex B bytes.

## Paired comparisons

Three alternating fresh-process pairs run on logical CPUs 2 and 4 of an
Intel Core i5-12450H. The Mediana consumer is .NET 11 Native AOT. The FFmpeg
decoder and rawvideo output each use one thread. CPU, elapsed time and peak
RSS are independent measures. The shared host also ran corpus transfers and
verification on other cores.

The 120-picture, 1920×1080 Bosphorus input uses the bitstream from the
[original UVG comparison](../2026-12-06-av1-uvg/README.md). FFmpeg copies the
compressed packets into a low-overhead OBU stream with temporal delimiters.
Each temporal unit is then wrapped as Annex B, with a frame-unit boundary
at each frame or frame-header OBU. The compressed picture data is preserved. The read
operation writes the normalized low-overhead OBUs. The decode operation
writes native YUV frame hashes in display order.

| Operation | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: |
| Bosphorus OBU read | 0.044 s / 0.044 s / 54.8 MB | 0.008 s / 0.007 s / 13.2 MB |
| Argon test60 decode | 0.035 s / 0.035 s / 57.2 MB | 0.008 s / 0.007 s / 18.5 MB |
| Bosphorus decode | 1.698 s / 1.049 s / 113.7 MB | 11.385 s / 11.381 s / 67.5 MB |

The packet outputs match across all 1,423,333 bytes. All 120 Bosphorus
frame hashes match libdav1d in every pair. The Argon picture matches libaom
and the official YUV MD5.

[Bosphorus input hashes](bosphorus-input.json) · [Measurements](measurements.jsonl) ·
[Ranges](ranges.csv) · [Output validation](validation.jsonl) · [Exact commands](metadata.json)

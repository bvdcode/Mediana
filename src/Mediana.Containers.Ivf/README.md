# IVF input

`IvfReaderFactory` opens version-zero IVF streams containing VP8, VP9 or
AV1. Register the factory with `MediaEngineBuilder.AddContainer` and register
the decoder for the required codec. The CLI uses the same registration.

Opening reads the 32-byte file header. The header's dimensions and length
field are preserved as native metadata. The sequential packet reader uses
the encoded frame lengths and reads to EOF. Every packet keeps its signed
64-bit presentation timestamp in the reduced IVF time base. Packet duration,
decode time and sync status are unavailable in the IVF frame header.

VP8 and VP9 packets use the existing access-unit representations. IVF AV1
uses `StreamFormats.Av1InBand`. Its sequence header travels with the
encoded OBUs and configures the decoder during packet submission.

The reader supports forward-only sources. Each returned packet owns its
buffer lease, and the caller owns the byte source.

[AOMedia IVF reader](https://aomedia.googlesource.com/aom/+/refs/tags/v3.8.2/common/ivfdec.c) ·
[AOMedia IVF header writer](https://aomedia.googlesource.com/aom/+/refs/tags/v3.8.2/common/ivfenc.c)

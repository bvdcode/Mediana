# VC-3 decoding

`Mediana.Codecs.Vc3` decodes DNxHD and DNxHR to native planar pixels.
The decoder reads the compression ID, geometry and sample precision
from each picture. It retains the source bit depth and applies the
VC-3 RGB transform when a macroblock signals it.

Register `Vc3DecoderFactory` with `AddVideoDecoder`. Register
`Vc3StreamMetadataReader` with `AddStreamMetadataReader` to expose
the opening profile, geometry, precision, scan type and color.

- `Mp4ReaderFactory` reads QuickTime `AVdn` and `AVdh` tracks.
  `OpenVideoAsync` provides indexed seeking. The MOV sample table
  supplies decode and presentation timing. Avid `AVdn` with a
  separately coded alpha matte exposes the matte as a fourth plane.
- `Vc3ReaderFactory` from `Mediana.Containers.Vc3` reads elementary
  VC-3 in coding order. Supply a `FrameRate` for timestamps and
  durations. The elementary stream carries no frame clock.
  Coding units use the profile-defined or explicitly signaled size.

The measured cases cover DNxHD adaptive macroblocks, DNxHR LB, SQ, HQX
and 444, and elementary streams with extended scanline indices.
Encoding and MXF wrapping have separate coverage entries. Earlier
variable-size elementary units without an explicit coding unit length
and premultiplied coded alpha are outside the current API coverage.

[VC-3 bitstream specification](https://pub.smpte.org/pub/st2019-1/)
· [2016 edition](https://pub.smpte.org/doc/st2019-1/20160518-pub/)

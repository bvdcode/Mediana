# HuffYUV decoding

`Mediana.Codecs.HuffYuv` decodes classic HuffYUV 1.x and 2.x in AVI.
It handles streams with fixed or transmitted Huffman tables, 8-bit YUV 4:2:2,
RGB24 and RGB32 with alpha, and left, gradient and YUV median prediction.
It also handles field-separated spatial prediction. RGB24 decodes to opaque
RGBA32, RGB32 retains alpha, and YUV decodes to planar YUV422P8.

Register `AviReaderFactory` and `HuffYuvDecoderFactory` on a
`MediaEngineBuilder` through `AddContainer` and `AddVideoDecoder`.
`OpenVideoAsync` provides decoded pictures and indexed seeking. Each
picture is independently decodable. The AVI index supplies the presentation
clock. The HuffYUV predictor's row stride describes spatial coding.

## FFVHUFF decoding

Register `FfvHuffDecoderFactory` from the same package. It decodes FFVHUFF
in AVI and Matroska `V_MS/VFW/FOURCC` tracks with an FFVH bitmap header.
Both layouts support stream or per-picture Huffman tables and indexed
seeking. The interleaved layout supports 8-bit YUV 4:2:0, YUV 4:2:2,
RGB24 and RGBA32. The planar layout supports grayscale, GBR and YUV in
the 8-, 9-, 10-, 12-, 14- and 16-bit combinations supported by the
bitstream, including selected alpha formats and 8-bit 4:1:0, 4:1:1 and
4:4:0. The decoder preserves native plane precision and alpha.

HuffYUV and FFVHUFF encoding are tracked separately in the format matrix.

[Classic HuffYUV samples and documentation](https://samples.ffmpeg.org/V-codecs/HuffYUV/)
· [Reference bitstream layout and fixed code tables](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/huffyuvdec.c)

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

The FFVHUFF variant, 12-bit-per-pixel YUV 4:2:0, and HuffYUV encoding
remain outside the supported formats.

[Classic HuffYUV samples and documentation](https://samples.ffmpeg.org/V-codecs/HuffYUV/)
· [Reference bitstream layout and fixed code tables](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/huffyuvdec.c)

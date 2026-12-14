# Lagarith decoding

`Mediana.Codecs.Lagarith` decodes eight-bit `LAGS` video in AVI. It
preserves planar GBR, straight alpha, YUV 4:2:2 and YUV 4:2:0 samples.
It supports solid pictures, independent range-coded channels, literal and
zero-run residuals, and constant planes. The per-picture type selects
the output layout. The AVI index supplies the presentation clock and
random access to each coded picture.

Register `AviReaderFactory` and `LagarithDecoderFactory` on a
`MediaEngineBuilder`, then open the source with `OpenVideoAsync`.
The CLI uses the same decoder for PNG previews.

Lagarith encoding, obsolete RGB arithmetic packets and reduced-resolution
packets remain outside this implementation.

[Lagarith Codec and original source](https://lags.leetcode.net/codec.html)
· [FFmpeg decoder](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/lagarith.c)
· [Whole-file comparisons](performance/results/2026-12-12-lagarith-avi/README.md)

# Ut Video decoding

`Mediana.Codecs.UtVideo` decodes classic eight-bit Huffman-coded AVI
streams with FourCCs `ULRG`, `ULRA`, `ULY0`, `ULY2`, `ULY4`, `ULH0`,
`ULH2` and `ULH4`. Pictures keep the coded YUV 4:2:0, 4:2:2, 4:4:4 or
planar GBR sample layout. `ULRA` preserves the fourth straight-alpha
plane. The YUV FourCC defines the BT.601 or BT.709 matrix.

The decoder supports independent bands, single-symbol Huffman planes,
left, gradient and median prediction, and field-separated prediction.
Each AVI video chunk carries one picture. The AVI index supplies presentation
timestamps, durations and random access.

Register `AviReaderFactory` and `UtVideoDecoderFactory` on a
`MediaEngineBuilder`, then open a video session with `OpenVideoAsync`.
The command line can use the same decoder to produce a PNG preview.

Ten-bit Pro, packed and FSE variants and Ut Video encoding remain outside
this implementation.

[Ut Video Codec Suite source](https://github.com/umezawatakeshi/utvideo)
· [FFmpeg FATE test cases](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/tests/fate/utvideo.mak)
· [Whole-file FATE and Xiph comparisons](performance/results/2026-12-12-ut-video/README.md)

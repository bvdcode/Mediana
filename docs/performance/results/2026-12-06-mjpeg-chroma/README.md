# Motion JPEG centered chroma reconstruction

Centered 4:2:0 and 4:2:2 pictures reconstruct chroma and write RGBA directly
from component rows. The row writer applies the centered phase in both
directions before rounding and repeats edge samples at the picture boundary.
Unrotated, centered JPEG still pictures share this path with Motion JPEG.
[JFIF spatial relationship of components](https://www.itu.int/rec/dologin_pub.asp?id=T-REC-T.871-201105-I%21%21PDF-E&lang=e&type=items#page=10)

The baseline `c66520cd` and current `1d93ff4c` are .NET 11 Linux x64 Native AOT
builds with the default instruction set. Five alternating fresh process pairs
share logical CPUs 2 and 4 of an Intel Core i5-12450H. Input and output are
RAM-backed. The consumer opens the video, decodes all pictures and writes native
RGBA frame hashes. It uses the same two AVI inputs and the 4:4:4 Matroska
test fixture as the [inverse transform comparison](../2026-12-06-mjpeg-idct/README.md#inputs).

## Before and after

All 240 frame hashes, presentation timestamps and durations agree in every
pair. A separate pixel test also compares against the general JPEG sample
cursor across odd sizes, chroma phases at the edges, padded strides and
reduced output. SIMD and scalar executions pass the same test.

| Input | Before CPU / elapsed / RSS | After CPU / elapsed / RSS |
| --- | ---: | ---: |
| Xiph Aerial 720p30 4:2:0 | 5,353.6 ms / 5,362.0 ms / 36.7 MB | 3,524.6 ms / 3,513.0 ms / 37.0 MB |
| Xiph Dancers 540p24 4:2:2 | 492.3 ms / 488.8 ms / 29.4 MB | 227.8 ms / 226.9 ms / 26.3 MB |
| Matroska 4:4:4 fixture | 10.1 ms / 9.7 ms / 18.4 MB | 9.9 ms / 9.4 ms / 18.4 MB |

[Process measurements](before-after-measurements.jsonl) ·
[Frame verification](before-after-validation.jsonl) ·
[Input hashes and commands](before-after-metadata.json)

## Decode against FFmpeg

The [same centered bilinear RGBA reference](../2026-12-06-mjpeg-idct/README.md#rgba-decode-against-ffmpeg)
runs with FFmpeg 6.1.1. Every output fingerprint agrees with its respective
decoder's earlier result for both input files. Pixel accuracy therefore
carries over from the complete raw comparison.

| Input | FFmpeg CPU / elapsed / RSS | Mediana CPU / elapsed / RSS | RGB PSNR | Max RGB error |
| --- | ---: | ---: | ---: | ---: |
| Xiph Aerial 720p30 4:2:0 | 2,933.1 ms / 1,864.3 ms / 102.2 MB | 3,464.1 ms / 3,458.8 ms / 36.7 MB | 64.22 dB | 3 |
| Xiph Dancers 540p24 4:2:2 | 460.1 ms / 303.3 ms / 79.9 MB | 230.9 ms / 228.4 ms / 29.2 MB | 72.68 dB | 3 |

[Measurements](measurements.jsonl) · [Ranges](ranges.csv) · [Frame verification](validation.jsonl) ·
[Input hashes and commands](metadata.json) · [Raw sample errors](../2026-12-06-mjpeg-idct/sample-quality.jsonl)

A separate Aerial profile contains 535 decoder stack observations. The inverse
transform accounts for 238 leaves, entropy reads and Huffman decoding account
for 176, and the centered chroma writer accounts for 42.
[Profile counts](profile.json)

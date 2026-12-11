# Motion JPEG video

`MjpegDecoderFactory` decodes complete JPEG pictures through the shared managed
JPEG component decoder. Register it as a video decoder; its codec identifier is
`mjpeg` and packet representation is `StreamFormats.Mjpeg`. Matroska `V_MJPEG`
tracks with progressive display geometry map to this representation without
requiring `CodecPrivate`, following the
[Matroska codec mapping](https://www.matroska.org/technical/codec_specs.html#v_mjpeg).

Ordinary packets carry one complete JPEG picture with its own quantization and
Huffman tables. Baseline, extended sequential and progressive eight-bit Huffman
pictures reuse the existing grayscale/RGB/YCbCr JPEG decoding path. The output is
straight RGBA8 with the packet's timestamp and duration. JPEG image orientation,
density and application metadata do not override video container presentation.
Explicit container SAR, primaries and transfer labels are retained. YCbCr-to-RGB
output currently requires the full-range BT.601 JPEG interpretation; other native
component matrices and arithmetic/lossless JPEG are outside this decoder's scope.

[OpenDML AVI1](https://www.jmcgowan.com/odmlff2.pdf#page=37) packets may contain one
baseline picture or two equal-height baseline fields. Both the original APP0
layout and the layout with field lengths are supported. AVI1 supplies the
standard Huffman tables when they are absent from the packet. Each field retains
its own quantization tables. Two fields write directly into alternate rows of
the same RGBA frame. Unlabelled AVI1 pairs use bottom-field-first row order, as
in the [FATE AVI1 reference](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/tests/ref/fate/mjpeg-ticket3229).
An explicit top-field-first stream description supplies the other order.
Single-field capture and field-subdivided AVI indexes remain open.

Random-access inspection verifies complete picture or field-pair framing and
JPEG header/table declarations without reconstructing samples. No previous
picture or entropy state is retained. Backpressure permits one pending output;
returned frames survive codec reset/disposal. Component planes share one owned
sample allocation, and video output writes directly into its final RGBA buffer.

`VideoPreparationOptions.RgbConversion` explicitly prepares opaque RGB pictures
for AVC encoding through the same orientation/scaling path as other video.
The CLI selects its standard BT.709 limited-range RGB conversion for video/HLS
encoding. Library callers choose the conversion policy themselves. No transparent
pixel is discarded implicitly.

Independent references cover all 36 pictures of 4:2:0, 4:2:2 and 4:4:4 Matroska
sources. FFmpeg-decoded component samples are reconstructed with documented
bilinear chroma and BT.601 equations. Maximum observed RGB differences are
3, 3 and 2 codes, with exact alpha, picture counts, dimensions, timestamps and SAR.
The JPEG still-image corpus additionally covers sequential, progressive,
multiscan, grayscale, restart and storage ownership behavior. Native tests run a
complete pooled Matroska MJPEG → RGB preparation → AVC/MPEG-TS operation and
then decode the source again.

## Encoding

`MjpegEncoderFactory` produces one progressive baseline JPEG packet per
picture. It accepts straight sRGB RGBA32 and matching planar full-range
8-bit JFIF samples. The planar path takes the source planes directly and
retains their subsampling. `JpegEncoder.GetComponentColor` gives the
required color interpretation for the chosen sampling.

Set `JpegEncodingOptions.OptimizeHuffmanTables` to build entropy tables
from each picture's symbol frequencies. Quantized coefficients and decoded
samples stay identical. The option holds the current picture's entropy
values in allocator-budgeted memory. The encoder reuses the capacity across
video pictures. The same option applies to standalone JPEG encoding and
supports nonseekable output.

The [AVI writer](avi.md#motion-jpeg-output) writes and indexes these packets.
[Encoding comparisons](performance/results/2026-12-10-mjpeg-encode/README.md)
cover complete Xiph Aerial and Dancers sequences, the forward transform
optimization, and result quality and size against FFmpeg.
[Per-picture Huffman measurements](performance/results/2026-12-10-mjpeg-huffman/README.md)
compare both entropy modes on the same sequences.

## Complete decode performance

The [OpenDML comparison](performance/results/2026-12-06-mjpeg-avi1/README.md)
drains the original FATE AVI1 file and checks both field rows and the
presentation timeline across empty chunks.

The [centered chroma comparison](performance/results/2026-12-06-mjpeg-chroma/README.md)
measures direct RGBA output from 4:2:0 and 4:2:2 component rows. It verifies
identical output and adds no intermediate upsampled image.

The [Native AOT corpus comparison](performance/results/2026-12-06-mjpeg-idct/README.md)
measures full-size inverse transforms on real 4:2:0 and 4:2:2 footage.
It includes identical before-and-after frame hashes, a centered bilinear
RGBA reference and a separate encode reference.

The pixel writer advances component coordinates incrementally and retains the
same integer bilinear rounding, clamped edges, orientation and chroma phase.
Coordinate divisions occur at row setup; power-of-two interpolation divisors
use exact shifts. No component-sized temporary plane or output copy is added.
Structural references cover all sampling factors from one to four, eight
orientations, both chroma phases, odd dimensions and padded component strides.

A generated five-second 1280×720, 24 fps, 4:2:0 MJPEG AVI was decoded to native
RGBA and SHA-256 hashes for all 120 pictures. Three before/after process pairs
used one pinned CPU, `DOTNET_PROCESSOR_COUNT=1` and disabled tiered compilation;
opening, decoding, hashing, output and disposal are included. Median results:

| Measure | Before | After |
| --- | ---: | ---: |
| CPU | 4864.937 ms | 3172.508 ms |
| Elapsed | 4886.512 ms | 3192.539 ms |
| Peak RSS | 74.70 MiB | 73.13 MiB |
| Total managed allocations | 588.56 MiB | 588.70 MiB |

Every picture hash is identical across all six runs. This is a complete decode
improvement of about 35% CPU on this source, not a claim about all JPEG files or
transcoding speed. Allocation totals use the default unpooled decoder storage;
callers can provide a shared pool through the public decode-session overload.
The reproducible command is the comparison tool's `video input.avi output.sha256`;
`video-pooled` runs the same operation with caller-owned pooled storage.

Three additional process pairs compared the optimized decoder with direct versus
pooled caller storage. Median total allocations fell from 588.69 to 13.02 MiB,
and median peak RSS from 75.64 to 58.04 MiB. CPU medians were 3234.429 and
3188.060 ms; the main benefit of pooling here is allocation pressure. Every frame
hash remained identical. Both session counters and the shared allocator returned
to zero after disposal. The pool remains caller-owned, and retained frames keep
only their own leases after a session closes.

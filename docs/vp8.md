# VP8 video

## Encoding

`Vp8EncoderFactory` accepts progressive 8-bit planar 4:2:0 frames
(`VideoPixelFormat.Yuv420P8`). Plane offsets, distinct strides and odd
dimensions are supported. Each accepted picture produces a visible
`StreamFormats.Vp8` packet with its original timestamp and duration.
The packet contains a coded frame suitable for [RTP](live-media.md#vp8-over-rtp-and-rtsp).
Container headers and RTP payload descriptors belong to the next stage.

```csharp
Vp8EncoderFactory factory = new(quantizerIndex: 32, keyFrameInterval: 30);
using Vp8Encoder encoder = factory.Create(format, timeBase, allocator);
foreach (VideoFrame frame in frames)
{
    encoder.TrySend(frame, cancellationToken);
    using MediaPacket packet = encoder.Receive(cancellationToken).Value;
    WriteFrame(packet);
}
encoder.CompleteInput();
```

For [camera input](video-guide.md#camera-buffers-and-display-output),
configure the shared preparation once. NV12 and NV21 preserve the
original YUV samples. The RGB option below selects a limited-range BT.601
matrix for opaque full-range RGB. Select a matrix appropriate for your source.

```csharp
VideoPreparationOptions options = new()
{
    OutputPixelFormat = VideoPixelFormat.Yuv420P8,
    RgbConversion = new() { Matrix = MatrixCoefficients.Bt601, Range = ColorRange.Limited }
};
using VideoPreparation preparation = new(cameraFormat, VideoDisplayMatrix.Identity, allocator, options);
using Vp8Encoder encoder = new Vp8EncoderFactory().Create(preparation.OutputFormat, timeBase, allocator);
foreach (VideoFrame frame in frames)
{
    using VideoFrame prepared = preparation.Apply(frame, cancellationToken);
    encoder.TrySend(prepared, cancellationToken);
    using MediaPacket packet = encoder.Receive(cancellationToken).Value;
    WriteFrame(packet);
}
encoder.CompleteInput();
```

The [camera input measurements](performance/results/2026-12-15-camera-input/README.md)
separate conversion time from complete frame preparation and encoding.

The quantizer index ranges from 0 to 127. Lower values usually retain more
detail. Index 0 still uses lossy quantization. The key frame interval
counts frames. A value of 1 makes every picture independent.
`RequestKeyFrame()` restarts the interval at the next accepted picture,
including after an outstanding packet has been consumed. `Reset()` drops
pending output and references. The next picture then starts a new sequence.

Inter pictures use the last reconstructed frame with integer-pixel luma
motion, interpolated chroma and an intra option for individual macroblocks.
There is no lookahead, frame reordering, target bitrate control or alpha
encoder in this packet path. Pixel storage for reconstruction, motion
contexts, partitions and output packets uses the caller's memory budget.
[Encoder measurements and decoder comparisons](performance/results/2026-12-15-vp8-encode/README.md)
cover portable code, AVX2 and Linux x64 Native AOT.

## Decoding

`Mediana.Codecs.Vp8` provides `Vp8DecoderFactory` for complete VP8 coded-frame
packets (`StreamFormats.Vp8`). It reconstructs planar 8-bit YUV420 directly
into caller-budgeted storage. Output and last/golden/alternate references
share immutable buffer leases. Retaining an output frame does not copy its
pixels; it keeps that allocation alive until the client releases it.

The decoder maintains frame probabilities, segmentation, reference updates,
sign biases, split motion vectors and loop-filter state. Hidden pictures
update decoding state without producing a displayed frame. Reset requires
a new keyframe. Keyframes may change picture dimensions; existing output
leases remain valid. Container color and pixel-geometry descriptions retain
their common precedence. Reserved bitstream versions and color spaces are
rejected.

The shared Matroska reader accepts both `matroska` and `webm` document types
and maps `V_VP8` without requiring CodecPrivate. IVF also supplies complete
VP8 coded-frame packets. For [VP8 over RTP and RTSP](live-media.md#vp8-over-rtp-and-rtsp),
the RTP receiver reassembles the same packet format. The CLI registers the same decoder as library clients.

WebM with `AlphaMode=1` uses `StreamFormats.Vp8WithAlpha`. The decoder reads
the coded alpha plane from `EncodedAlphaPlane.Kind` and maintains separate
VP8 reference state for color and alpha. The visible output is planar
`VideoPixelFormat.Yuva420P8` with straight alpha. Each displayed color picture
requires a matching displayed alpha picture in this representation. An indexed
restart verifies independent coded frames for both layers. The color planes
are reconstructed in the output allocation, and the fourth plane receives
the luma samples from the alpha decoder. Alpha reference surfaces store only
luma. The decoder consumes the chroma coefficient syntax and preserves its
effect on luma filtering.
[WebM alpha channel](https://wiki.webmproject.org/alpha-channel)

Correctness checks compare every visible YUV sample against independent
native decoding on eight synthetic streams: versions 0–3, odd dimensions,
noise, motion, repeated keyframes and four hidden alternate-reference
pictures. The same corpus is decoded again after reset. WebM integration
checks whole-file decoding, repeated indexed seeks, complete AVC encoding,
allocation budgets and reference ownership. These checks cover a defined
corpus and do not establish conformance for every possible VP8 stream.

- [VP8 format and decoding guide, RFC 6386](https://www.rfc-editor.org/rfc/rfc6386)
- [Matroska VP8 mapping](https://www.matroska.org/technical/codec_specs.html#v_vp8)
- [Reconstruction corpus](../tests/Mediana.Tests/Data/Vp8/README.md)

## Complete decode performance

[Loop filtering on FATE and Xiph](performance/results/2026-12-10-vp8-loop-filter/README.md)
compares eight-lane SIMD edge filtering with the previous scalar filter.
Vertical edges use the shared x86 byte transpose. Both builds retain
the original YUV and YUVA samples.

[Sub-pixel prediction on FATE and Xiph](performance/results/2026-12-10-vp8-motion/README.md)
compares the four-lane SIMD predictor with the earlier scalar predictor on
opaque and alpha video, including 720p50 and 1080p50.

[FATE and Xiph alpha measurements](performance/results/2026-12-10-vp8-luma-alpha/README.md)
compare full process costs and native output before and after luma-only alpha
reconstruction, with a two-thread libvpx reference.

[December 1 results](performance/results/2026-12-01-video-codecs/README.md)
compare three complete VP8 decodes with FFmpeg 6.1.1 on .NET 11 Native AOT.

Mediana records CPU and elapsed time from the operation inside a fresh .NET
process, including compilation reached within it. It excludes host startup before
the operation. FFmpeg records the complete child process, including executable
startup. Peak RSS covers each process lifetime. These boundaries differ by
startup work and must be retained when interpreting close results.

A single pinned CPU decoded and hashed every visible YUV row, writing one
SHA-256 record per picture. Fresh .NET processes used a shared buffer pool,
one processor and disabled tiered compilation. FFmpeg used one decoder
thread and the same SHA-256 frame output. These are complete operations,
including opening, decoding and output, rather than isolated transform timings.

Three alternating runs of a synthetic 1280x720, 24 fps, ten-second VP8 file
showed the following medians before and after using coefficient end positions
to select the DC reconstruction path directly:

| Metric | Before | After |
| --- | ---: | ---: |
| CPU time | 5.303 s | 2.989 s |
| Elapsed time | 5.423 s | 2.999 s |
| Peak RSS | 57.92 MiB | 57.87 MiB |
| Managed allocations | 12.35 MiB | 12.41 MiB |

All 240 per-picture hashes match both versions and FFmpeg. FFmpeg's three-run
median CPU was 1.603 s and peak RSS was 68.12 MiB. This workload remains about
1.86 times slower than FFmpeg; the memory figures describe this process and
corpus, not universal bounds.

A full minute constructed from six repetitions of the source contained
1,440 pictures. CPU decreased from 31.317 to 16.156 s; elapsed time decreased
from 31.760 to 16.517 s. Peak RSS was 64.91 and 65.43 MiB respectively, with
24.63 MiB managed allocations for both. All 1,440 hashes match FFmpeg, which
used 7.839 CPU seconds and 67.86 MiB peak RSS. This is a duration check on a
repeated source, not an independently varied minute of content.

A separate 640x360 generated-noise source (96 pictures) reduced median CPU
from 1.136 to 0.945 s across three runs. Median peak RSS was 51.52 and
51.86 MiB; managed allocations were 3.01 and 3.60 MiB. All before/after
picture hashes match. Allocation differences include process startup and
pool behavior; no image-sized allocation was added by the change.

The sampling profile attributed about 682 ms to repeatedly scanning the
coefficient array from the inverse-transform path. The entropy reader
already knows the final nonzero position, so reconstruction now uses that
value. General transforms and the WebP encoder retain their common checked
entry point. The eight exact reconstruction streams, the scalar execution
path, 199 WebP tests and the complete Native AOT executable passed after
this change.

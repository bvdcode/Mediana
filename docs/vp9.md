# VP9 video decoding

`Mediana.Codecs.Vp9` exposes `Vp9DecoderFactory` for VP9 access units
(`StreamFormats.Vp9` and `StreamFormats.Vp9WithAlpha`). Register it with
`MediaEngineBuilder` and use the shared Matroska reader for WebM or MKV.
The CLI uses the same factory.

The decoder reconstructs profiles 0–3 with 8-, 10- and 12-bit samples,
4:2:0, 4:2:2, 4:4:0 and 4:4:4 sampling, planar RGB, lossless transforms,
segmentation, compound and scaled motion prediction, loop filtering and
between-picture probability adaptation. Hidden pictures update reference
state; show-existing pictures retain reference pixels with the current
packet's presentation timing. Superframes may prefix a visible picture
with hidden pictures. An access unit carries at most one visible picture
and its timestamp; multiple visible pictures require separate timed inputs.

Output uses caller-budgeted native planar storage. Precision above eight
bits occupies the low bits of native-endian unsigned 16-bit words.
`PlanarVideoPixelFormat` describes color model, precision and sampling;
RGB plane order is G/B/R. Output frames and reference pictures share immutable
leases. Retaining a frame keeps its allocation alive without copying pixels.
Cancellation, reset, failure and disposal release decoder-owned leases.
Reset requires a new keyframe.

The Matroska reader maps VP9 tracks with `AlphaMode=1` to
`StreamFormats.Vp9WithAlpha`. The decoder combines Profile 0 color with
the luma from the separately coded `EncodedAlphaPlane.Kind` access unit,
publishing straight YUVA420 at eight bits. The two access units have
independent reference state. The alpha decoder retains only luma samples
and still reads the chroma coefficients needed for entropy and filter state.
A seek can restart only at a packet that starts with a keyframe in both
units. A show-existing color picture uses the current packet's alpha.
[Matroska AlphaMode](https://www.rfc-editor.org/rfc/rfc9559.html#section-5.1.4.1.28.4)

The shared processing API converts these planar formats to SDR sRGB previews
without a full-resolution RGB intermediate. Explicit video preparation can
reduce precision and chroma sampling directly before AVC encoding. The
sequence preparation can accept source resolution changes when they resolve
to the same configured output geometry and color interpretation. It rejects
changes requiring a new encoder configuration. HDR tone mapping is a separate
operation.

Container color and sample geometry descriptions keep their normal precedence.
Native VP9 rendering dimensions determine sample aspect when the container
does not override it. The common indexed video session supplies seeking.
The shared IVF reader supplies complete access units for standalone VP9.

## Verification

The [WebM alpha comparisons](performance/results/2026-12-10-vp9-alpha/README.md)
verify all four native planes, indexed seeks and independently coded Xiph
720p50 and 1080p50 sequences.
The [luma-only alpha comparisons](performance/results/2026-12-10-vp9-luma-alpha/README.md)
verify the same four planes while measuring the cost of alpha reconstruction.

The [packed multiply-add comparisons](performance/results/2026-12-10-vp9-interpolation/README.md)
cover fractional motion at eight, ten and twelve bits. All 225 original FATE
VP9 WebM vectors retain their native picture hashes and timing.

The [FATE HDR10+ WebM check](performance/results/2026-12-10-webm-hdr10-plus/README.md)
verifies the original ITU-T T.35 packet data and the decoded 10-bit picture.

The [FATE Profile 0 inventory](performance/results/2026-12-06-vp9-fate-profile0/README.md)
compares all 214 WebM inputs and 1,897 visible pictures with FFmpeg. It
includes regression inputs for a retained segmentation map used by
successive pictures with different block layouts.

The reconstruction corpus contains 14 independently encoded sequences.
Every visible picture is compared by native-plane SHA-256, including repeated
decoding after reset. Coverage includes all four profiles, all supported
sampling layouts, RGB, odd dimensions, multiple tile rows/columns, lossless
pictures, error resilience, hidden alternate references, probability
adaptation, and resolution changes using scaled inter references. WebM tests
exercise complete decoding, previews, repeated indexed seeks and complete
AVC encoding. Independent kernel fixtures also cover arithmetic decisions,
transforms, intra prediction, motion vectors, interpolation and filtering.
The complete Native AOT executable and the VP9 suite with hardware intrinsics disabled also passed. These checks cover the recorded corpus rather than every conforming stream.

## Complete decode performance

The [FATE Profiles 1–3 series](performance/results/2026-12-06-vp9-fate-profiles/README.md)
compares complete WebM decode with FFmpeg in five fresh-process pairs per
input. All 130 native picture hashes and presentation timestamps match across
eight-, ten- and twelve-bit inputs. These measurements include process startup.

The [Foreman and Bosphorus series](performance/results/2026-12-06-vp9-sustained/README.md)
measures SIMD motion interpolation on 120- and 300-picture sequences with
8-bit 4:4:4, 10-bit 4:2:0 and 12-bit 4:4:4 samples. It records whole-process
CPU, elapsed time, peak RSS and native-frame verification.

The [deblocking series](performance/results/2026-12-06-vp9-loop-filter/README.md)
repeats those four inputs after sharing filter thresholds and adjacent-edge
setup. It includes filter profiles at eight, ten and twelve bits.

[December 1 results](performance/results/2026-12-01-video-codecs/README.md)
compare three complete VP9 decodes with FFmpeg 6.1.1 on .NET 11 Native AOT.

Mediana records CPU and elapsed time from the operation inside a fresh .NET
process, including compilation reached within it. It excludes host startup before
the operation. FFmpeg records the complete child process, including executable
startup. Peak RSS covers each process lifetime. These boundaries differ by
startup work and must be retained when interpreting close results.

Fresh processes opened WebM, decoded and SHA-256-hashed every visible plane,
and wrote one hash record per picture. Both implementations ran on one
pinned CPU; FFmpeg used one decoder thread. The .NET comparison disabled
tiered compilation and used the shared memory pool. Timings include opening,
decoding and output, not only the computational kernels.

Three alternating runs of a synthetic 1280 × 720, 24 fps, ten-second source
gave these medians:

| Metric | Before | After |
| --- | ---: | ---: |
| CPU | 5.255 s | 3.473 s |
| Elapsed | 5.255 s | 3.473 s |
| Peak RSS | 62.10 MiB | 60.48 MiB |
| Managed allocations | 18.20 MiB | 16.15 MiB |

The changes reuse coefficient storage across blocks, copy integer-position
predictions directly, vectorize integer compound averaging and compute filter
parameters for four adjacent lines together. A sampling profile identified
buffer clearing and filter setup as substantial costs. All 240 picture hashes
match before, after and FFmpeg. FFmpeg's median CPU was 1.220 s, so this
workload remains approximately 2.85 times slower.

A minute made from six repetitions of the source contained 1440 pictures.
CPU decreased from 30.085 to 18.976 s. Peak RSS changed from 66.29 to
66.50 MiB, and managed allocations from 27.34 to 27.48 MiB. All hashes match
FFmpeg, which used 7.319 CPU seconds. This checks sustained duration on a
repeated source, not a separately varied minute.

A separate 640 × 360 source with generated temporal noise contained 96
pictures. CPU decreased from 1.201 to 1.115 s; peak RSS was 52.26 and
52.43 MiB, with 4.13 and 4.33 MiB managed allocations respectively. All
hashes match FFmpeg, whose CPU time was 0.224 s. The smaller gain and larger
remaining gap on noise show that the first source does not represent all
VP9 workloads.

The comparison entry point is `video-pooled` in
`benchmarks/Mediana.MediaComparison/Operations`. Native libraries are used
only for independent reference generation and comparison, not decoding in
Mediana.

- [VP9 bitstream and decoding specification](https://storage.googleapis.com/downloads.webmproject.org/docs/vp9/vp9-bitstream-specification-v0.7-20170222-draft.pdf)
- [Matroska VP9 mapping](https://www.matroska.org/technical/codec_specs.html#v_vp9)
- [Reconstruction corpus](../tests/Mediana.Codecs.Vp9.Tests/Data/README.md)

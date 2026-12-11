# VP8 luma-only alpha reconstruction

[VP8 decoder](../../../vp8.md) · [Video reports](../../reports-video.md) ·
[Earlier FATE alpha verification](../2026-12-10-vp8-fate-alpha/README.md)

The VP8 stream that carries transparency uses its luma samples as the alpha
plane. Mediana keeps only that plane in its reference surfaces. It consumes
the original chroma coefficient symbols, including their neighboring contexts
and contribution to luma loop-filter decisions. Chroma prediction, inverse
transforms, filtering and reference samples are unnecessary for this output.
Eight regression streams compare padded luma with full reconstruction,
including coded chroma, hidden frames, odd geometry and versions 0–3.
[WebM alpha channel](https://wiki.webmproject.org/alpha-channel) ·
[RFC 6386 coefficient contexts](https://www.rfc-editor.org/rfc/rfc6386.html#section-13.3)

The original [FATE alpha WebM](https://fate-suite.ffmpeg.org/vp8_alpha/)
and its opaque DASH control retain their published encoded bytes. The two
larger inputs combine the first 100 pictures of Xiph sequences. Park Joy
uses the luma of Old Town Cross as alpha at 720p50. Crowd Run uses the luma
of Ducks Take Off as alpha at 1080p50. FFmpeg 6.1.1 writes the alpha tracks
with no MaxBlockAdditionID. Both Mediana builds accept BlockAddID 1 in
compatible mode with a warning, preserving the original generated files.
[Xiph source collection](https://media.xiph.org/video/derf/) ·
[Input recipes and fingerprints](xiph-inputs.json)

## Before and after

Three alternating fresh-process pairs use logical CPUs 2 and 4 on an
Intel Core i5-12450H with Linux x64 .NET 11 Native AOT. Both builds decode
to EOF and hash every visible plane. The 1,132 frame hashes and clocks
and all decoded durations are identical between builds. Values are medians.

| Input | `502e05c0` CPU / elapsed / peak RSS | `1f2d9e25` CPU / elapsed / peak RSS | CPU change | CPU ranges before / after |
| --- | ---: | ---: | ---: | ---: |
| FATE alpha, 320×213 | 0.244 s / 0.234 s / 22.2 MB | 0.209 s / 0.201 s / 21.9 MB | -14.1% | 0.241–0.301 / 0.209–0.247 s |
| Xiph alpha, 720p50 | 5.978 s / 5.971 s / 45.4 MB | 5.184 s / 5.173 s / 42.7 MB | -13.3% | 5.919–6.311 / 5.069–5.243 s |
| Xiph alpha, 1080p50 | 16.523 s / 16.515 s / 74.8 MB | 13.869 s / 13.858 s / 67.6 MB | -16.1% | 16.189–16.531 / 13.853–14.049 s |
| FATE opaque control, 640×360 | 3.439 s / 3.390 s / 28.8 MB | 3.322 s / 3.320 s / 28.7 MB | -3.4% | 3.392–3.446 / 3.297–3.359 s |

The operation also records total managed allocations and the maximum live
media-buffer capacity observed at frame output. Process RSS includes other
memory, including idle buffer rentals.

| Input | Before managed / live buffer bytes | After managed / live buffer bytes |
| --- | ---: | ---: |
| FATE alpha, 320×213 | 4.06 MB / 0.96 MB | 4.08 MB / 0.96 MB |
| Xiph alpha, 720p50 | 41.27 MB / 18.93 MB | 35.03 MB / 15.78 MB |
| Xiph alpha, 1080p50 | 81.69 MB / 37.81 MB | 66.99 MB / 31.52 MB |
| FATE opaque control, 640×360 | 9.44 MB / 1.71 MB | 9.40 MB / 1.71 MB |

[Allocation measurements](allocation-measurements.jsonl)

## FFmpeg comparison

FFmpeg 6.1.1 permits two libvpx threads and one rawvideo output thread.
All decoded pixels and presentation timestamps match, including alpha.
The Xiph and opaque DASH inputs also match frame durations. The original
FATE alpha file retains the duration behavior in the previous report.
The CLI exports a PNG after a 700 ms seek in the 720p WebM. All 921,600
alpha samples match libvpx at that timestamp. [PNG verification](cli-preview.json)

| Input | Pictures / native bytes | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / FFmpeg CPU |
| --- | ---: | ---: | ---: | ---: |
| FATE alpha, 320×213 | 120 / 20,467,200 | 0.118 s / 0.107 s / 58.1 MB | 0.213 s / 0.205 s / 22.4 MB | 1.80× |
| Xiph alpha, 720p50 | 100 / 230,400,000 | 1.110 s / 0.771 s / 98.4 MB | 5.110 s / 5.101 s / 42.7 MB | 4.60× |
| Xiph alpha, 1080p50 | 100 / 518,400,000 | 2.537 s / 1.702 s / 154.9 MB | 13.992 s / 13.982 s / 67.6 MB | 5.52× |
| FATE opaque control, 640×360 | 812 / 280,627,200 | 1.092 s / 0.779 s / 59.6 MB | 3.472 s / 3.423 s / 28.8 MB | 3.18× |

[Process measurements](measurements.jsonl) · [Frame validation](validation.jsonl) ·
[Commands and fingerprints](metadata.json) · [Build identities](builds.json)

## CPU profile

Three additional processes per build decode the 720p alpha input on
logical CPU 0 with a nominal 2,503 µs sampling interval. All six runs
produce identical output hashes. Counts are executable leaf samples.

| Native leaf group | Before | After |
| --- | ---: | ---: |
| Inter prediction | 3,803 | 3,169 |
| Loop filter | 2,411 | 2,136 |
| Residual reconstruction | 124 | 147 |
| Coefficient token parsing | 182 | 171 |
| All sampled locations | 7,435 | 6,466 |

[Sample counts](profile.json)

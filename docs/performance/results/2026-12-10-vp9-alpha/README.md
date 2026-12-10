# VP9 with alpha in WebM

[VP9 decoding](../../../vp9.md) · [VP8 and VP9 comparisons](../../video-vpx.md) ·
[Matroska AlphaMode](https://www.rfc-editor.org/rfc/rfc9559.html#section-5.1.4.1.28.4) ·
[FFmpeg 6.1.1 libvpx decoder](https://github.com/FFmpeg/FFmpeg/blob/n6.1.1/libavcodec/libvpxdec.c)

The profile 0 decoder consumes the color and alpha access units with
independent reference state. The Matroska reader exposes the coded alpha
through the existing packet side-data contract. A normal visible picture
appends the alpha samples to the color allocation before publishing its
four native planes. A show-existing color picture uses the current alpha
with the referenced color. Seeking requires a keyframe in both streams.

The independently encoded 96 × 64 fixture is rejected by Mediana
`8a9476fa` and decoded to EOF by `130db37d`. Tests cover metadata, all
four native planes, indexed seeks, paired keyframe detection, show-existing
color and missing alpha. All 93 VP9 tests pass with hardware intrinsics
enabled and disabled.

## Single logical CPU

Three alternating fresh-process runs pin both executables to logical
CPU 2 on an Intel Core i5-12450H. Mediana `130db37d` is Linux x64 .NET 11
Native AOT. FFmpeg 6.1.1 uses one libvpx-vp9 decode thread and one rawvideo
output thread. Both commands decode to EOF and hash every visible
sample. The 720p and 1080p inputs combine the first 100 pictures of Xiph
color and alpha sources. Figures are process medians.

| Input | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / FFmpeg CPU |
| --- | ---: | ---: | ---: | ---: |
| Reference fixture, 96×64 | 12 | 0.037 s / 0.038 s / 56.3 MB | 0.013 s / 0.014 s / 19.1 MB | 0.36× |
| Xiph Park Joy and Old Town Cross, 720p50 | 100 | 1.955 s / 1.956 s / 75.2 MB | 5.667 s / 5.667 s / 51.0 MB | 2.90× |
| Xiph Crowd Run and Ducks Take Off, 1080p50 | 100 | 4.895 s / 4.896 s / 101.5 MB | 16.063 s / 16.065 s / 85.6 MB | 3.28× |
| FATE opaque intra-only control | 7 | 0.063 s / 0.065 s / 57.8 MB | 0.051 s / 0.052 s / 20.6 MB | 0.81× |

The Xiph rows match bit for bit, including all PTS and frame durations.
On the 12 fps fixture all four planes match and the maximum PTS difference
is below 0.334 ms. Mediana uses the declared 83,333,333 ns DefaultDuration
in compatible mode. FFmpeg keeps the 1 ms container clock. The opaque
control matches the previous Mediana output byte for byte. Its seven
pixel hashes and PTS match FFmpeg. Two inferred durations differ by
1 ms and Mediana leaves the final duration unknown.

[Process measurements](measurements.jsonl) · [Commands and input fingerprints](metadata.json) ·
[Quality results](validation.jsonl) · [Xiph encoding commands](xiph-inputs.json)

[Fixture clocks, Mediana](original-alpha-mediana.framehash) ·
[Fixture clocks, FFmpeg](original-alpha-ffmpeg.framehash) ·
[FATE control clocks, Mediana](fate-vp9-intra-only-mediana.framehash) ·
[FATE control clocks, FFmpeg](fate-vp9-intra-only-ffmpeg.framehash)

## CPU profile

One separate decode per Xiph input uses logical CPU 0 and process CPU
sampling at a nominal 2,503 µs interval. Both complete outputs match the
measured Mediana framehash files.

| Leaf samples | Xiph 720p50 | Xiph 1080p50 |
| --- | ---: | ---: |
| Interior fractional motion filter | 541 | 1,379 |
| Boolean reader | 374 | 982 |
| Coefficient reader | 237 | 683 |
| Loop filter and edge iteration | 307 | 873 |
| All locations | 2,332 | 6,634 |

[Native symbol samples](profile.json)

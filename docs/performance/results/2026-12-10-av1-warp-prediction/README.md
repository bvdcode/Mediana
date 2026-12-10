# AV1 warped motion prediction

[AV1 reports](../../reports-av1.md) · [Earlier tile-list comparisons](../2026-12-10-av1-argon-tile-lists/README.md)

The horizontal pass clips each source window once per row, then applies the
eight-tap filter. The vertical pass reads contiguous columns of signed
16-bit intermediate samples. The x86 path uses packed multiply-add into
32-bit lanes. Other CPUs can use widened vector products or the scalar
path. Partial blocks evaluate only their required rows and columns.
[AV1 block warp process](https://aomediacodec.github.io/av1-spec/#block-warp-process) ·
[AOMedia high-depth warped prediction](https://aomedia.googlesource.com/aom/+/refs/tags/v3.8.2/av1/common/x86/highbd_warp_plane_sse4.c)

## Before and after

Three alternating fresh-process pairs use .NET 11 Native AOT on logical CPU
6 of an Intel Core i5-12450H. Tile-list flows decode all anchors and lists,
then hash native YUV1D. Ordinary MP4 flows write one native sample hash per
picture and its presentation clock. Every repetition on both builds
produces the same output for its input. Medians include demuxing, decoding
and hashing.

| Input | Pictures | Before CPU / elapsed / peak RSS | After CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: | ---: |
| Argon Professional Special `test23` | 10 | 1.845 s / 1.845 s / 219.4 MB | 1.621 s / 1.622 s / 219.3 MB | -12.1% |
| Argon Main Special `test34` | 50 | 2.254 s / 2.254 s / 124.8 MB | 2.228 s / 2.232 s / 124.8 MB | -1.2% |
| Argon High Special `test32` | 50 | 3.452 s / 3.584 s / 350.9 MB | 3.269 s / 3.625 s / 350.9 MB | -5.3% |
| UVG Bosphorus 1080p Main | 120 | 7.756 s / 7.758 s / 62.3 MB | 7.755 s / 7.756 s / 62.4 MB | 0.0% |
| Xiph Foreman CIF Main | 300 | 2.954 s / 2.955 s / 23.5 MB | 2.514 s / 2.516 s / 23.3 MB | -14.9% |
| Motion sequence 960×540 Main 10 | 144 | 2.223 s / 2.231 s / 40.0 MB | 2.230 s / 2.232 s / 40.1 MB | +0.3% |
| Xiph Hearthstone 720p High RGB | 300 | 10.436 s / 10.437 s / 83.9 MB | 10.554 s / 10.564 s / 84.1 MB | +1.1% |

[Process measurements](before-after-measurements.jsonl) · [Whole-output validation](before-after-validation.jsonl) ·
[Inputs and build identities](before-after-metadata.json)

## CPU profile

Three separate runs per build decode full tile lists and write to
`/dev/null` on logical CPU 6. Counts use a nominal 2,503 µs process sampling
interval and include all symbols in the warped prediction implementation.

| Input | Warped samples before / after | All samples before / after |
| --- | ---: | ---: |
| Argon Professional Special `test23` | 448 / 126 | 2,285 / 1,818 |
| Argon Main Special `test34` | 54 / 13 | 2,670 / 2,451 |
| Argon High Special `test32` | 502 / 137 | 4,297 / 3,688 |

[Earlier profile](../2026-12-10-av1-argon-tile-lists/profile.json) · [Updated profile](profile.json)

## Comparison with libaom

The three sustained Argon inputs run three fresh alternating pairs on the
same logical CPU. Both decoders write complete YUV1D to a regular file on
Linux tmpfs. Outside timing, every output matches the packaged MD5,
independent SHA-256 and expected size. The comparison uses the AOMedia
example linked to Ubuntu's optimized libaom 3.8.2.

| Input | libaom CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / libaom CPU |
| --- | ---: | ---: | ---: |
| Main Special `test34` | 0.594 s / 0.594 s / 239.4 MB | 2.133 s / 2.134 s / 120.5 MB | 3.59× |
| High Special `test32` | 1.356 s / 1.357 s / 858.5 MB | 3.095 s / 3.096 s / 346.7 MB | 2.28× |
| Professional Special `test23` | 0.629 s / 0.629 s / 428.6 MB | 1.547 s / 1.581 s / 215.6 MB | 2.46× |

[Measurements](measurements.jsonl) · [Whole-output validation](validation.jsonl) ·
[Builds and scope](measurements.metadata.json)

## Corpus regression checks

All 618 AV1 tests pass with hardware intrinsics enabled and disabled. The
Native AOT build matches Argon on all 571 tile-list files, including all
6,928 composed pictures and 35,666,352,128 native bytes. The separate
ordinary Argon selection matches all 499 pictures across 54 inputs.
All 337 frame hashes and presentation timestamps in the 17 FATE IVF files
match FFmpeg. IVF frame durations remain unavailable in these comparisons.

[Argon tile lists](argon-tile-regression.jsonl) · [Tile-list settings](argon-tile-regression.metadata.json) ·
[Argon ordinary streams](argon-frame-regression.jsonl) · [Ordinary stream settings](argon-frame-regression.metadata.json) ·
[FATE verification](fate-regression.jsonl) · [FATE inputs and commands](fate-regression.metadata.json)

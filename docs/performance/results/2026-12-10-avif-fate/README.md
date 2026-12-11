# AVIF still-image decode on FATE and UVG

[Performance index](../../README.md) · [AVIF APIs](../../../image-inspection.md#avif) ·
[AOMedia AVIF specification](https://aomediacodec.github.io/av1-avif/)

The managed AV1 decoder receives each coded item with its `av1C` configuration.
The shared HEIF graph assembles grid tiles, applies item transforms and
composites straight alpha. The decode writes source-color RGBA8 directly to a
caller-allocated frame. The CLI applies the common preview color pipeline to
produce an sRGB PNG.

## FATE coverage

All seven original FATE AVIF inputs decode. The set covers directly coded YUV
and RGB, 8- and 12-bit color, multiple extents and grid-derived primary and
alpha images. Five outputs match the libavif scalar-color reference byte
for byte. The two 512×600 grids each have a maximum error of one blue code;
their color and alpha dimensions agree and all alpha values match.

`implied_grid.avif` has final zero-length extents against file and `idat`
sources. Mediana interprets these as ending at the source boundary, according
to ISO/IEC 14496-12 §8.11.3.1. libavif 1.4.2 rejects the original at item
selection. Its correctness run uses a copy with the same payload bytes and
the three lengths explicitly set to 8, 8 and 160 bytes for items 1, 14 and 28.
All other correctness and timed comparisons use the original input on both
sides. The CLI probes the original as a 4-column by 3-row grid and exports
a 512×600 RGBA PNG. [FATE inventory](fate-inventory.jsonl) ·
[FFmpeg implied-extent conformance case](https://github.com/FFmpeg/FFmpeg/blob/master/tests/fate/mov.mak)

## Color reconstruction before and after

The initial AVIF build passes nearest-neighbor chroma through the separable
upsampler. The optimized build reads the corresponding chroma samples
directly during RGBA row conversion. The shared HEIF filtering path still
handles bilinear, bicubic and Lanczos reconstruction. All six complete
RGBA8 outputs are byte-identical across the initial and optimized builds.

Three alternating fresh-process pairs per variant run on logical CPUs 2 and 4
of an Intel Core i5-12450H. Both Mediana builds use Linux x64 .NET 11 Native AOT.
The runs read the whole input and write raw RGBA8 to the same scratch
filesystem. The measurements include startup and output writes.
All process values are medians.

| Input and chroma filter | Initial CPU / elapsed / peak RSS | Optimized CPU / elapsed / peak RSS | CPU change |
| --- | ---: | ---: | ---: |
| FATE still image, 352×288 4:2:0, nearest | 27.37 / 28.19 ms / 6.8 MB | 31.60 / 39.23 ms / 6.6 MB | +15.4% |
| FATE multiple extents, 160×120, nearest | 8.89 / 11.42 ms / 6.0 MB | 8.17 / 8.85 ms / 6.0 MB | -8.2% |
| FATE planar RGB, 512×384 12-bit, nearest | 28.75 / 29.33 ms / 8.3 MB | 29.12 / 29.43 ms / 8.1 MB | +1.3% |
| FATE 10-bit color and alpha grids, 512×600, nearest | 92.37 / 64.54 ms / 11.8 MB | 95.88 / 62.59 ms / 11.7 MB | +3.8% |
| UVG Bosphorus, 3840×2160 10-bit, nearest | 1065.50 / 1068.55 ms / 70.0 MB | 1008.64 / 1008.78 ms / 69.7 MB | -5.3% |
| UVG Bosphorus, 3840×2160 10-bit, bilinear | 1137.26 / 1139.63 ms / 69.9 MB | 1126.07 / 1128.30 ms / 70.0 MB | -1.0% |

The three 352×288 pairs show higher startup-inclusive CPU for the optimized
build. Nine additional pairs have overlapping CPU ranges and medians of 32.88
and 31.04 ms. All nine output pairs are byte-identical.
[Repeat measurements](small-repeat-measurements.jsonl) · [Repeat validation](small-repeat-validation.jsonl) ·
[Repeat commands](small-repeat-metadata.json)

## Paired libavif comparisons

The reference uses libavif 1.4.2 with the dav1d backend, a two-thread allowance
and the selected chroma filter. The scalar-color cases use libavif's own color
conversion. The default-color comparison includes libavif's optimized color
implementation. The scheduler alternates both comparison series within the
same run. Every color difference includes all four eight-bit channels.

| Input and chroma filter | Reference color path | libavif CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Mediana / libavif CPU | Maximum error / RMSE |
| --- | --- | ---: | ---: | ---: | ---: |
| FATE still image, 352×288 4:2:0, nearest | scalar color backend | 10.02 / 10.92 ms / 6.7 MB | 33.41 / 34.00 ms / 6.7 MB | 3.33× | 0 / 0.0000 |
| FATE multiple extents, 160×120, nearest | scalar color backend | 5.01 / 5.40 ms / 6.1 MB | 8.26 / 8.82 ms / 6.0 MB | 1.65× | 0 / 0.0000 |
| FATE planar RGB, 512×384 12-bit, nearest | scalar color backend | 13.96 / 14.31 ms / 9.3 MB | 32.80 / 33.92 ms / 8.4 MB | 2.35× | 0 / 0.0000 |
| FATE 10-bit color and alpha grids, 512×600, nearest | scalar color backend | 16.69 / 19.19 ms / 12.1 MB | 101.72 / 67.90 ms / 10.6 MB | 6.10× | 1 / 0.0031 |
| UVG Bosphorus, 3840×2160 10-bit, nearest | scalar color backend | 178.64 / 175.15 ms / 95.6 MB | 1004.49 / 1007.50 ms / 69.9 MB | 5.62× | 1 / 0.0061 |
| UVG Bosphorus, 3840×2160 10-bit, bilinear | scalar color backend | 302.36 / 292.91 ms / 95.4 MB | 1076.71 / 1077.97 ms / 69.9 MB | 3.56× | 1 / 0.2283 |
| UVG Bosphorus, 3840×2160 10-bit, nearest | default color backend | 107.11 / 103.03 ms / 95.6 MB | 996.83 / 1001.76 ms / 69.9 MB | 9.31× | 7 / 1.5824 |

The UVG input is the first frame of Bosphorus 3840×2160 120 fps YUV420P10,
encoded with FFmpeg 6.1.1 and libaom AV1 at CRF 24, CPU-used 7 and still-picture
mode. The AVIF contains 139,982 bytes. It declares limited-range BT.709.
Source RGBA8 is 33,177,600 bytes. These comparisons exclude subsequent ICC,
HDR tone mapping and PNG encoding.

Prepare the timed UVG input from the first 24,883,200 bytes of the
`Bosphorus_3840x2160_120fps_420_10bit_YUV.yuv` archive member.

```sh
ffmpeg -nostdin -f rawvideo -pixel_format yuv420p10le -video_size 3840x2160 \
  -framerate 120 -i bosphorus-2160p10.yuv -frames:v 1 -c:v libaom-av1 \
  -threads 2 -cpu-used 7 -crf 24 -still-picture 1 -colorspace bt709 \
  -color_primaries bt709 -color_trc bt709 -color_range tv \
  -chroma_sample_location left -f avif bosphorus-2160p10.avif
```

[Measurements](measurements.jsonl) · [Complete pixel comparisons](validation.jsonl) ·
[Commands and inputs](metadata.json) · [Binary fingerprints](builds.json)

## CPU profile

Three fresh processes per build decode the nearest-filter 4K workload on
logical CPU 0. The Native AOT leaf samples use a nominal 2,503 µs CPU interval.
All six runs write identical RGBA8. Chroma row reconstruction accounts for
127 of 1,405 samples before optimization and zero of 1,284 afterward. AV1
inverse transforms account for 684 samples in each build, or 53% in the final
profile. [Symbol counts](profile.json)

The five AVIF tests, 35 HEIF and raster regressions, and all 613 AV1 tests
pass. The remaining AVIF operations include premultiplied alpha, gain-map
application, layer selection, animation and encoding.

# Image and animation performance

[Performance index](README.md) · [Measurement contract](methodology.md)

HEIF is the image container family; HEIC normally carries HEVC-coded images.
The first HEIC reference here is **libheif + libde265**. AVIF uses HEIF structure
with AV1 and needs its own decoder/measurement. These tools are benchmark references.

<!-- comparisons:start -->

| Case | Operation / representative workload | Implementation | Track | Compared with | CPU model | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |
| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| <a id="heic-photo-12mp"></a>`heic-photo-12mp` | decode: 12 MP real photograph to source-color RGBA8 (no ICC transform); nearest-neighbor chroma | Partial | ordinary | libheif + libde265 | Intel Core i5-12450H | 635 ms / 576 ms / 77 MB | 1,167 ms / 686 ms / 68 MB | +19.0% | +83.7% | [Measurements](results/2026-12-01-refresh/README.md) · Source-color RGBA8 max error 1, RMSE 0.140 |
| <a id="heic-photo-200mp"></a>`heic-photo-200mp` | decode: 199.76 MP real tiled photograph to source-color RGBA8 (no ICC transform); nearest-neighbor chroma | Partial | heavy | libheif + libde265 | Intel Core i5-12450H | 6,127 ms / 4,985 ms / 1127 MB | 11,485 ms / 6,055 ms / 875 MB | +21.5% | +87.4% | [Measurements](results/2026-12-01-refresh/README.md) · Source-color RGBA8 max error 1, RMSE 0.132 |
| <a id="heic-preview"></a>`heic-preview` | decode: Real ICC-profiled photograph to full-size PNG | Partial | ordinary | libheif + libde265 / heif-convert | Intel Core i5-12450H | 2,925 ms / 2,852 ms / 65 MB | 2,335 ms / 1,694 ms / 136 MB | -40.6% | -20.2% | [Measurements](results/2026-12-01-refresh/README.md) · ICC-normalized RGBA8 RMSE 1.534, max error 64. Timed color and chroma policies differ |
| <a id="jpeg-photo"></a>`jpeg-photo` | decode: 2560-square baseline JPEG photograph to PNG | Partial | ordinary | libjpeg-turbo 3.2.0 / Pillow 13.0.0 | Intel Core i5-12450H | 1,657 ms / 1,691 ms / 74 MB | 953 ms / 1,001 ms / 64 MB | -40.8% | -42.5% | [Measurements](results/2026-12-01-refresh/README.md) · 2560×2560 RGBA8 RMSE 0.239, max error 3 |
| <a id="jpeg-photo-progressive"></a>`jpeg-photo-progressive` | decode: 2560-square progressive JPEG photograph to PNG | Partial | ordinary | libjpeg-turbo 3.2.0 / Pillow 13.0.0 | Intel Core i5-12450H | 1,697 ms / 1,698 ms / 75 MB | 1,007 ms / 994 ms / 77 MB | -41.5% | -40.7% | [Measurements](results/2026-12-01-refresh/README.md) · 2560×2560 RGBA8 RMSE 0.239, max error 3 |
| <a id="png-large"></a>`png-large` | decode: 2560-square noninterlaced RGBA photograph to PNG | Partial | heavy | FFmpeg | Intel Core i5-12450H | 1,105 ms / 1,108 ms / 130 MB | 707 ms / 692 ms / 63 MB | -37.6% | -36.1% | [Measurements](results/2026-12-01-refresh/README.md) · All RGBA bytes match |
| <a id="webp-still"></a>`webp-still` | decode: 2560-square lossy VP8 photograph to PNG | Partial | ordinary | libwebp 1.6.0 / Pillow | Intel Core i5-12450H | 1,501 ms / 1,514 ms / 128 MB | 722 ms / 752 ms / 63 MB | -50.3% | -51.9% | [Measurements](results/2026-12-01-refresh/README.md) · 2560×2560 RGBA8 RMSE 0.059, max error 1 |
| <a id="webp-still-lossless"></a>`webp-still-lossless` | decode: 2560-square lossless VP8L photograph with alpha to PNG | Partial | ordinary | libwebp 1.6.0 / Pillow | Intel Core i5-12450H | 1,773 ms / 1,774 ms / 143 MB | 759 ms / 756 ms / 60 MB | -57.4% | -57.2% | [Measurements](results/2026-12-01-refresh/README.md) · All RGBA bytes match |
| <a id="webp-animation"></a>`webp-animation` | decode: All 177 composited RGBA frames of a 512-square lossless animation | Partial | heavy | libwebp 1.3.2 | Intel Core i5-12450H | 105 ms / 106 ms / 7 MB | 344 ms / 292 ms / 29 MB | +176.4% | +227.2% | [Measurements](results/2026-12-01-refresh/README.md) · All 177 composited RGBA frames match |
| <a id="webp-encode"></a>`webp-encode` | encode: 2560-square photograph with alpha to lossless WebP | Partial | ordinary | libwebp 1.3.2 / cwebp | Intel Core i5-12450H | 3,950 ms / 3,951 ms / 212 MB | 627 ms / 626 ms / 130 MB | -84.2% | -84.1% | [Measurements](results/2026-12-01-refresh/README.md) · Both lossless outputs decode exactly to their source. Encoded sizes differ |
| <a id="webp-encode-lossy"></a>`webp-encode-lossy` | encode: 2560-square photograph with alpha to lossy WebP; quality setting 75; source error and size measured | Partial | ordinary | libwebp 1.3.2 / cwebp | Intel Core i5-12450H | 842 ms / 760 ms / 145 MB | 745 ms / 744 ms / 93 MB | -2.1% | -11.6% | [Measurements](results/2026-12-01-refresh/README.md) · Source RGBA RMSE 4.753 reference / 4.361 Mediana. Encoded sizes differ |
| <a id="raster-pages"></a>`raster-pages` | decode: Complete single-page 2560-square RGB LZW TIFF to PNG | Partial | ordinary | FFmpeg | Intel Core i5-12450H | 685 ms / 686 ms / 121 MB | 683 ms / 670 ms / 69 MB | -2.4% | -0.3% | [Measurements](results/2026-12-01-refresh/README.md) · All RGBA bytes match |
| <a id="jp2-scan"></a>`jp2-scan` | decode: 2560-square 8-bit reversible JP2 photograph with 512-square tiles | Partial | heavy | OpenJPEG 2.5.0 | Intel Core i5-12450H | 5,480 ms / 5,481 ms / 89 MB | 6,441 ms / 6,429 ms / 339 MB | +17.3% | +17.5% | [Measurements](results/2026-12-01-refresh/README.md) · All RGBA bytes match |
| <a id="jbig2-scan"></a>`jbig2-scan` | process: Complete 2048x3072 monochrome MMR text/rule page to PNG | — | heavy | jbig2dec 0.20 | Intel Core i5-12450H | 13 ms / 14 ms / 4 MB | 21 ms / 25 ms / 26 MB | +79.9% | +67.8% | [Measurements](results/2026-12-01-jbig2/README.md) · All RGBA bytes match |
| <a id="pdf-scan"></a>`pdf-scan` | render: Letter page containing a 2560-square JPEG and grayscale soft mask at 96 DPI | Partial | heavy | Poppler 26.05.0 | Intel Core i5-12450H | 471 ms / 482 ms / 16 MB | 853 ms / 840 ms / 176 MB | +74.4% | +81.0% | [Measurements](results/2026-12-01-refresh/README.md) · 816×1056 RGBA8 RMSE 10.190, max error 242 |
| <a id="svg-scene"></a>`svg-scene` | render: 2560-square scene; 180 gradient circles plus clipping and Gaussian blur | Partial | heavy | librsvg 2.58.0 | Intel Core i5-12450H | 1,588 ms / 1,582 ms / 179 MB | 9,495 ms / 9,169 ms / 1072 MB | +479.6% | +497.9% | [Measurements](results/2026-12-01-refresh/README.md) · 2560×2560 RGBA8 RMSE 0.896, max error 76 |
| <a id="tgs-animation"></a>`tgs-animation` | render: All 180 frames of a 512-square 44-layer sticker; supersampling 1 | Partial | heavy | rlottie ea06d2f | Intel Core i5-12450H | 492 ms / 510 ms / 10 MB | 1,540 ms / 1,547 ms / 37 MB | +203.4% | +212.8% | [Measurements](results/2026-12-01-refresh/README.md) · All 180 RGBA frames compared. RMSE 11.438 |
| <a id="avif-fate-420"></a>`avif-fate-420` | decode: FATE still image, 352×288 4:2:0, nearest chroma, to source-color RGBA8 | Partial | ordinary | libavif 1.4.2 / dav1d (scalar color backend) | Intel Core i5-12450H | 10 ms / 11 ms / 7 MB | 33 ms / 34 ms / 7 MB | +211.5% | +233.3% | [Measurements](results/2026-12-10-avif-fate/README.md) · RGBA8 max error 0, RMSE 0.0000 |
| <a id="avif-fate-extents"></a>`avif-fate-extents` | decode: FATE multiple extents, 160×120, nearest chroma, to source-color RGBA8 | Partial | ordinary | libavif 1.4.2 / dav1d (scalar color backend) | Intel Core i5-12450H | 5 ms / 5 ms / 6 MB | 8 ms / 9 ms / 6 MB | +63.3% | +64.7% | [Measurements](results/2026-12-10-avif-fate/README.md) · RGBA8 max error 0, RMSE 0.0000 |
| <a id="avif-fate-12bit-gbr"></a>`avif-fate-12bit-gbr` | decode: FATE planar RGB, 512×384 12-bit, nearest chroma, to source-color RGBA8 | Partial | ordinary | libavif 1.4.2 / dav1d (scalar color backend) | Intel Core i5-12450H | 14 ms / 14 ms / 9 MB | 33 ms / 34 ms / 8 MB | +137.0% | +134.9% | [Measurements](results/2026-12-10-avif-fate/README.md) · RGBA8 max error 0, RMSE 0.0000 |
| <a id="avif-fate-grid-alpha"></a>`avif-fate-grid-alpha` | decode: FATE 10-bit color and alpha grids, 512×600, nearest chroma, to source-color RGBA8 | Partial | ordinary | libavif 1.4.2 / dav1d (scalar color backend) | Intel Core i5-12450H | 17 ms / 19 ms / 12 MB | 102 ms / 68 ms / 11 MB | +253.8% | +509.6% | [Measurements](results/2026-12-10-avif-fate/README.md) · RGBA8 max error 1, RMSE 0.0031 |
| <a id="avif-uvg-4k-nearest"></a>`avif-uvg-4k-nearest` | decode: UVG Bosphorus, 3840×2160 10-bit, nearest chroma, to source-color RGBA8 | Partial | heavy | libavif 1.4.2 / dav1d (scalar color backend) | Intel Core i5-12450H | 179 ms / 175 ms / 96 MB | 1,004 ms / 1,007 ms / 70 MB | +475.2% | +462.3% | [Measurements](results/2026-12-10-avif-fate/README.md) · RGBA8 max error 1, RMSE 0.0061 |
| <a id="avif-uvg-4k-bilinear"></a>`avif-uvg-4k-bilinear` | decode: UVG Bosphorus, 3840×2160 10-bit, bilinear chroma, to source-color RGBA8 | Partial | heavy | libavif 1.4.2 / dav1d (scalar color backend) | Intel Core i5-12450H | 302 ms / 293 ms / 95 MB | 1,077 ms / 1,078 ms / 70 MB | +268.0% | +256.1% | [Measurements](results/2026-12-10-avif-fate/README.md) · RGBA8 max error 1, RMSE 0.2283 |
| <a id="avif-uvg-4k-native-reference"></a>`avif-uvg-4k-native-reference` | decode: UVG Bosphorus, 3840×2160 10-bit, nearest chroma, to source-color RGBA8 | Partial | heavy | libavif 1.4.2 / dav1d (default color backend) | Intel Core i5-12450H | 107 ms / 103 ms / 96 MB | 997 ms / 1,002 ms / 70 MB | +872.3% | +830.6% | [Measurements](results/2026-12-10-avif-fate/README.md) · RGBA8 max error 7, RMSE 1.5824 |

<!-- comparisons:end -->

## HEIC direction and chroma reconstruction

A HEIC workload identifies the operation direction and the chroma reconstruction
method separately. The decoder exposes [four reconstruction kernels](../chroma-reconstruction.md).
Bilinear is the current default. The original paired measurements explicitly use
nearest neighbor; their timings do not establish the cost of another kernel.

| Direction / stage | Method | Reconstruction / trade-off | Mediana status | Reference / measurements |
| --- | --- | --- | --- | --- |
| Decode: chroma expansion | Nearest neighbor | One sample; least filtering work, possible stepped color edges | Implemented | libheif/libde265; [paired 12 MP](#heic-photo-12mp) and [200 MP](#heic-photo-200mp); [current four-mode runs](../chroma-reconstruction.md#whole-file-measurements) |
| Decode: chroma expansion | Bilinear | Two taps per subsampled axis; smooth edges, possible color-detail blur | Implemented; default | [Complete 12 MP and 200 MP runs](../chroma-reconstruction.md#whole-file-measurements); native sample-location/edge behavior differs |
| Decode: chroma expansion | Bicubic (Catmull-Rom) | Four taps per subsampled axis; broader reconstruction, possible overshoot | Implemented | [Complete 12 MP and 200 MP runs](../chroma-reconstruction.md#whole-file-measurements); independent component-plane checks |
| Decode: chroma expansion | Lanczos3 | Six taps per subsampled axis; windowed sinc, possible ringing | Implemented | [Complete 12 MP and 200 MP runs](../chroma-reconstruction.md#whole-file-measurements); radius-three window and independent component-plane checks |
| Encode: HEVC image and HEIF writing | Separate encoder operation | Subsampling, compression and output quality need separate checks | Not implemented | Decoder results do not establish encoding support |

Nearest neighbor repeats a color sample; bilinear mixes neighboring samples;
bicubic uses a wider cubic neighborhood; Lanczos uses a windowed sinc filter.
Compare speed, memory and color-edge quality with the same chroma siting, range,
precision and color transform. The method name alone does not establish identical
filter coefficients or boundary handling. Encoding needs separate chroma
subsampling, compression quality, file-size and timing checks.

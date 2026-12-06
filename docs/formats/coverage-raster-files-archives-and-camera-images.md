# Raster files, archives and camera images

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#raster-files-archives-and-camera-images)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="gif87a"></a>`gif87a` | GIF — GIF87a still images | .gif | D ◐ · E □ | A | [gif](sources.md#gif) | — |
| <a id="gif89a"></a>`gif89a` | GIF — GIF89a transparency and animation | .gif | D ◐ · E □ | A | Disposal, palette changes, timing and loop metadata require independent samples. [gif](sources.md#gif) | — |
| <a id="bmp-rgb"></a>`bmp-rgb` | BMP — Uncompressed palettes / RGB / bitfields | .bmp .dib | D ◐ · E □ | A | [bmp-dds](sources.md#bmp-dds) | — |
| <a id="bmp-rle"></a>`bmp-rle` | BMP — RLE4 / RLE8 | .bmp .dib | D ◐ · E □ | B | [bmp-dds](sources.md#bmp-dds) | — |
| <a id="bmp-v5"></a>`bmp-v5` | BMP — V4/V5 color and alpha | .bmp | D ◐ · E □ | B | [bmp-dds](sources.md#bmp-dds) | — |
| <a id="tiff-strips"></a>`tiff-strips` | TIFF — Classic TIFF, strips and tiles | .tif .tiff | D ◐ · E □ | A | Both byte orders, planar configurations, multipage and native precision. [tiff](sources.md#tiff) | — |
| <a id="tiff-bigtiff"></a>`tiff-bigtiff` | BigTIFF — 64-bit offsets and sizes | .tif .tiff .btf | D ◐ · E □ | B | [tiff](sources.md#tiff), [discovery](sources.md#discovery) | — |
| <a id="tiff-packbits"></a>`tiff-packbits` | TIFF — PackBits compression | .tif .tiff | D ◐ · E □ | A | [tiff](sources.md#tiff) | — |
| <a id="tiff-lzw"></a>`tiff-lzw` | TIFF — LZW compression and predictors | .tif .tiff | D ◐ · E □ | A | [tiff](sources.md#tiff) | [raster-pages](../performance/images.md#raster-pages) |
| <a id="tiff-deflate"></a>`tiff-deflate` | TIFF — Deflate compression and predictors | .tif .tiff | D ◐ · E □ | A | [tiff](sources.md#tiff) | — |
| <a id="tiff-jpeg"></a>`tiff-jpeg` | TIFF — JPEG compression mappings | .tif .tiff | D ◐ · E □ | B | Compression 7 with shared tables and gray/RGB/YCbCr/CMYK pixel references; legacy compression 6 remains open. [tiff](sources.md#tiff), [jpeg](sources.md#jpeg) | — |
| <a id="tiff-fax"></a>`tiff-fax` | TIFF — CCITT fax compression | .tif .tiff | D ◐ · E □ | A | [tiff](sources.md#tiff), [jbig](sources.md#jbig) | — |
| <a id="tga"></a>`tga` | TGA — Raw/RLE truecolor, indexed and alpha | .tga | D ◐ · E □ | B | [discovery](sources.md#discovery) | — |
| <a id="pcx"></a>`pcx` | PCX — Palette / RGB RLE | .pcx | R ◐ · D □ · E □ | C | Header metadata and palettes; raster decoding remains open. [discovery](sources.md#discovery) | — |
| <a id="sgi"></a>`sgi` | SGI RGB — Raw/RLE planar images | .sgi .rgb .rgba | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="pbm"></a>`pbm` | Netpbm PBM — Plain/binary monochrome | .pbm | D ◐ · E □ | B | [pnm](sources.md#pnm) | — |
| <a id="pgm"></a>`pgm` | Netpbm PGM — Plain/binary grayscale | .pgm | D ◐ · E □ | B | [pnm](sources.md#pnm) | — |
| <a id="ppm"></a>`ppm` | Netpbm PPM — Plain/binary RGB | .ppm .pnm | D ◐ · E □ | B | [pnm](sources.md#pnm) | — |
| <a id="pam"></a>`pam` | Netpbm PAM — Arbitrary tuple images | .pam | D □ · E □ | B | [pnm](sources.md#pnm) | — |
| <a id="qoi"></a>`qoi` | QOI — Lossless RGB/RGBA | .qoi | D ◐ · E □ | B | [qoi](sources.md#qoi) | — |
| <a id="farbfeld"></a>`farbfeld` | farbfeld — 16-bit RGBA | .ff | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="psd"></a>`psd` | Photoshop PSD — Composite, layers, masks and channels | .psd | R ◐ · D ◐ · E □ | B | Metadata and embedded JPEG or raw RGB thumbnail previews. [psd](sources.md#psd) | — |
| <a id="psb"></a>`psb` | Photoshop PSB — Large-document structure | .psb | R ◐ · D ◐ · E □ | C | Metadata and embedded JPEG or raw RGB thumbnail previews with 64-bit layer-section lengths. [psd](sources.md#psd) | — |
| <a id="insp"></a>`insp` | Insta360 INSP — Primary JPEG from a camera photograph | .insp | R ◐ · D ◐ | C | Static preview in the stored camera projection. [insp](sources.md#insp) | — |
| <a id="ora"></a>`ora` | OpenRaster — Layered image package | .ora | D □ · E □ | B | [discovery](sources.md#discovery) | — |
| <a id="xcf"></a>`xcf` | GIMP XCF — Layered image revisions | .xcf | R ◐ · D ◐ · E □ | C | Static previews using supported 8-bit raster layers and normal blending. [xcf](sources.md#xcf) | — |
| <a id="icns"></a>`icns` | Apple ICNS — Multi-resolution icons | .icns | D □ · E □ | B | [discovery](sources.md#discovery) | — |
| <a id="ico"></a>`ico` | Windows ICO / CUR — Multi-image icons and cursors | .ico .cur | D ◐ · E □ | A | Embedded PNG and DIB entries are distinct payloads. [bmp-dds](sources.md#bmp-dds), [discovery](sources.md#discovery) | — |
| <a id="ani"></a>`ani` | Windows ANI — Animated cursors | .ani | D ◐ · E □ | C | [riff](sources.md#riff), [discovery](sources.md#discovery) | — |
| <a id="dng"></a>`dng` | Digital Negative — DNG raw and rendered previews | .dng | D □ · E □ | B | Raw sample decode, demosaic/color processing and embedded previews are different operations. [tiff](sources.md#tiff) | — |
| <a id="raw-cr2"></a>`raw-cr2` | Canon RAW — CR2 | .cr2 | D □ | C | Camera-specific unpacking, metadata and color calibration need sourced coverage. [discovery](sources.md#discovery) | — |
| <a id="raw-cr3"></a>`raw-cr3` | Canon RAW — CR3 / CRX | .cr3 | R ◐ · D □ | C | [discovery](sources.md#discovery) | — |
| <a id="raw-nef"></a>`raw-nef` | Nikon RAW — NEF / NRW | .nef .nrw | R ◐ · D □ | C | [discovery](sources.md#discovery) | — |
| <a id="raw-arw"></a>`raw-arw` | Sony RAW — ARW / SR2 | .arw .sr2 | D □ | C | [discovery](sources.md#discovery) | — |
| <a id="raw-raf"></a>`raw-raf` | Fujifilm RAW — RAF Bayer / X-Trans | .raf | R ◐ · D □ | C | [discovery](sources.md#discovery) | — |
| <a id="raw-other"></a>`raw-other` | Camera RAW — ORF / RW2 / PEF / SRW families | .orf .rw2 .pef .srw | R ◐ · D □ | C | Split by documented coding process and camera family before implementation. [discovery](sources.md#discovery) | — |

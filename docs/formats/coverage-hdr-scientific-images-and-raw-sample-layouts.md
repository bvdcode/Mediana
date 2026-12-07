# HDR, scientific images and raw sample layouts

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#hdr-scientific-images-and-raw-sample-layouts)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="exr-scanline"></a>`exr-scanline` | OpenEXR — Scanline images | .exr | R ◐ · D ◐ · E □ | B | [openexr](sources.md#openexr) | — |
| <a id="exr-tiled"></a>`exr-tiled` | OpenEXR — Tiled, mipmapped and ripmapped images | .exr | D □ · E □ | B | [openexr](sources.md#openexr) | — |
| <a id="exr-multipart"></a>`exr-multipart` | OpenEXR — Multipart and multiview images | .exr | D ◐ · E □ | C | [openexr](sources.md#openexr) | — |
| <a id="exr-deep"></a>`exr-deep` | OpenEXR — Deep samples | .exr | D □ · E □ | C | [openexr](sources.md#openexr) | — |
| <a id="exr-compression"></a>`exr-compression` | OpenEXR — PIZ / ZIP / PXR24 / B44 / DWA families | .exr | D □ · E □ | B | Split each accepted compression family into its own row before implementation. [openexr](sources.md#openexr) | — |
| <a id="radiance-hdr"></a>`radiance-hdr` | Radiance HDR — RGBE / XYZE images | .hdr .pic | D □ · E □ | B | [discovery](sources.md#discovery) | — |
| <a id="pfm"></a>`pfm` | Portable FloatMap — Floating-point gray/RGB | .pfm | D □ · E □ | B | [pnm](sources.md#pnm) | — |
| <a id="dpx"></a>`dpx` | DPX — Digital motion-picture samples | .dpx | D □ · E □ | C | [mxf](sources.md#mxf), [discovery](sources.md#discovery) | — |
| <a id="cineon"></a>`cineon` | Cineon — Logarithmic film samples | .cin | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="fits"></a>`fits` | FITS — Astronomical image arrays | .fits .fit .fts | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="raw-rgb"></a>`raw-rgb` | Raw RGB — RGB/BGR packed integer samples | .rgb .bgr .raw | D □ · E □ | B | Requires explicit dimensions, stride, precision and component order. [gpu-textures](sources.md#gpu-textures) | — |
| <a id="raw-rgba"></a>`raw-rgba` | Raw RGBA — RGBA/BGRA and alpha conventions | .rgba .bgra .raw | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="raw-yuv-planar"></a>`raw-yuv-planar` | Raw YUV — Planar 4:2:0 / 4:2:2 / 4:4:4 | .yuv | D □ · E □ | A | Stored frame planes already exist; complete raw-file import/export remains open. [h264](sources.md#h264), [gpu-textures](sources.md#gpu-textures) | — |
| <a id="raw-yuv-semi"></a>`raw-yuv-semi` | Raw YUV — NV12 / NV21 / P010 / P016 | .yuv | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="raw-yuv-packed"></a>`raw-yuv-packed` | Raw YUV — YUY2 / UYVY / v210 | .yuv | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="raw-float"></a>`raw-float` | Raw raster — Half/float/double component arrays | .raw | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |

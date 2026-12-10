# Image and texture containers

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#image-and-texture-containers)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="heif-wrapper"></a>`heif-wrapper` | HEIF — Image item graph and derived items | .heif .heic | R ◐ · W □ | A | Current HEIC item graph includes grids, identity, overlays, transforms and alpha. [heif](sources.md#heif) | [Image and animation performance (3)](../performance/images.md#heic-photo-12mp) |
| <a id="avif-wrapper"></a>`avif-wrapper` | AVIF — HEIF AV1 image item mapping | .avif | R ◐ · W □ | A | Reads primary images, derived grids, alpha relationships, explicit and implied extents. [AVIF API](../image-inspection.md#avif). [avif](sources.md#avif) | [Image and animation performance (11)](../performance/images.md#avif-fate-420) |
| <a id="jp2-wrapper"></a>`jp2-wrapper` | JP2 — JPEG 2000 Part 1 file format | .jp2 | R ◐ · W □ | A | Current reader supports a subset of color and channel boxes. [jpeg2000](sources.md#jpeg2000) | [jp2-scan](../performance/images.md#jp2-scan) |
| <a id="jpx-wrapper"></a>`jpx-wrapper` | JPX — JPEG 2000 Part 2 file format | .jpx .jpf | R □ · W □ | B | Composition, multiple codestreams and additional color/channel mappings. [jpeg2000](sources.md#jpeg2000) | — |
| <a id="mj2-wrapper"></a>`mj2-wrapper` | Motion JPEG 2000 — JPEG 2000 Part 3 file format | .mj2 .mjp2 | R □ · W □ | C | [jpeg2000](sources.md#jpeg2000) | — |
| <a id="jxl-wrapper"></a>`jxl-wrapper` | JPEG XL — Part 2 boxed file format | .jxl | R □ · W □ | A | Boxes, metadata and codestream fragmentation are distinct from coding modes. [jpegxl](sources.md#jpegxl) | — |
| <a id="ktx1-wrapper"></a>`ktx1-wrapper` | KTX — Version 1 texture container | .ktx | R □ · W □ | B | [ktx](sources.md#ktx) | — |
| <a id="ktx2-wrapper"></a>`ktx2-wrapper` | KTX — Version 2 texture container | .ktx2 | R □ · W □ | B | Supercompression, levels, layers, faces and format descriptors are independent checks. [ktx](sources.md#ktx) | — |
| <a id="dds-wrapper"></a>`dds-wrapper` | DDS — Legacy and DX10 texture headers | .dds | R □ · W □ | B | [bmp-dds](sources.md#bmp-dds) | — |

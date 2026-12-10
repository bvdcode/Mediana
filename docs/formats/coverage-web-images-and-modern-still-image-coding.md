# Web images and modern still-image coding

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#web-images-and-modern-still-image-coding)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="png-gray"></a>`png-gray` | PNG — Grayscale, 1/2/4/8/16-bit | .png | D ◐ · E □ | A | Current decode expands to RGBA8; native 16-bit output and grayscale encoding are open. [png](sources.md#png) | — |
| <a id="png-rgb"></a>`png-rgb` | PNG — Truecolor RGB, 8/16-bit | .png | D ◐ · E □ | A | [png](sources.md#png) | — |
| <a id="png-indexed"></a>`png-indexed` | PNG — Indexed color, 1/2/4/8-bit | .png | D ◐ · E □ | A | [png](sources.md#png) | — |
| <a id="png-alpha"></a>`png-alpha` | PNG — Grayscale/truecolor with alpha, 8/16-bit | .png | D ◐ · E ◐ | A | Current encoder emits noninterlaced straight-alpha RGBA8 sRGB only. [png](sources.md#png) | [png-large](../performance/images.md#png-large) |
| <a id="png-adam7"></a>`png-adam7` | PNG — Adam7 interlace | .png | D ◐ · E □ | A | [png](sources.md#png) | — |
| <a id="apng"></a>`apng` | APNG — Animated PNG with frame disposal/blending | .png .apng | D □ · E □ | A | [png](sources.md#png) | — |
| <a id="webp-lossy"></a>`webp-lossy` | WebP — Lossy VP8 image | .webp | D ◐ · E ◐ | A | Managed VP8 keyframe encoding with quality 0-100 and lossless alpha; keyframe decoding includes segmentation and deblocking. [webp](sources.md#webp) | [Image and animation performance (2)](../performance/images.md#webp-still) |
| <a id="webp-lossless"></a>`webp-lossless` | WebP — Lossless VP8L image | .webp | D ◐ · E ◐ | A | VP8L encoding and decoding preserve straight RGBA8 exactly, including transparent RGB. [webp](sources.md#webp) | [Image and animation performance (2)](../performance/images.md#webp-still-lossless) |
| <a id="webp-extended"></a>`webp-extended` | WebP — Extended RIFF, alpha and metadata | .webp | D ◐ · E ◐ | A | VP8X canvas flags, raw or lossless-compressed ALPH and unchanged ICC/EXIF/XMP payloads. [webp](sources.md#webp) | [Image and animation performance (2)](../performance/images.md#webp-still-lossless) |
| <a id="webp-animation"></a>`webp-animation` | WebP — Animated extended WebP | .webp | D ◐ · E ◐ | A | Incremental VP8/VP8L or mixed frames, partial rectangles, blending, disposal, background, loop count and metadata; CLI exports TGS/video sequences. [webp](sources.md#webp) | [webp-animation](../performance/images.md#webp-animation) |
| <a id="avif-still"></a>`avif-still` | AVIF — Still image, Baseline/Advanced profiles | .avif | D ◐ · E □ | A | Decodes AV1 primary image items and derived grids to source-color RGBA8; CLI converts to sRGB. [avif](sources.md#avif), [av1](sources.md#av1) | [Image and animation performance (11)](../performance/images.md#avif-fate-420) |
| <a id="avif-alpha"></a>`avif-alpha` | AVIF — Auxiliary alpha images | .avif | D ◐ · E □ | A | Decodes straight alpha items and derived grids. Premultiplied AVIF remains open. [avif](sources.md#avif) | [avif-fate-grid-alpha](../performance/images.md#avif-fate-grid-alpha) |
| <a id="avif-hdr"></a>`avif-hdr` | AVIF — 10/12-bit and HDR presentation | .avif | D ◐ · E □ | A | Decodes 10/12-bit items to source-color RGBA8 with CICP and ICC metadata. CLI supports HDR preview tone mapping of the base image; gain-map application remains open. [avif](sources.md#avif), [av1](sources.md#av1) | [Image and animation performance (9)](../performance/images.md#avif-fate-12bit-gbr) |
| <a id="avif-sequence"></a>`avif-sequence` | AVIF — Image sequences / animation | .avif .avifs | D □ · E □ | A | [avif](sources.md#avif) | — |
| <a id="heic-main"></a>`heic-main` | HEIC — HEVC Main still-image coding, 8-bit | .heic .heif | D ◐ · E □ | A | Current intra-only implementation; general inter-frame HEVC is separate. [heif](sources.md#heif), [h265](sources.md#h265) | [Image and animation performance (3)](../performance/images.md#heic-photo-12mp) |
| <a id="heic-main10"></a>`heic-main10` | HEIC — HEVC Main 10 still-image coding | .heic .heif | D ◐ · E □ | A | Current implementation reconstructs a supported 10-bit intra subset. [heif](sources.md#heif), [h265](sources.md#h265) | — |
| <a id="heic-rext"></a>`heic-rext` | HEIC — Range-extension still images | .heic .heif | D ◐ · E □ | B | Current subset includes monochrome/4:2:2/4:4:4 at 8/10-bit; not general RExt conformance. [heif](sources.md#heif), [h265](sources.md#h265) | — |
| <a id="heic-sequence"></a>`heic-sequence` | HEIC — Timed image sequences | .heic .heif | D □ · E □ | B | [heif](sources.md#heif), [h265](sources.md#h265) | — |
| <a id="heif-jpeg"></a>`heif-jpeg` | HEIF — JPEG-coded image items | .heif | D □ · E □ | B | [heif](sources.md#heif), [jpeg](sources.md#jpeg) | — |
| <a id="heif-j2k"></a>`heif-j2k` | HEIF — JPEG 2000-coded image items | .heif .hej2 | D □ · E □ | B | [heif](sources.md#heif), [jpeg2000](sources.md#jpeg2000) | — |
| <a id="jxl-modular"></a>`jxl-modular` | JPEG XL — Part 1 Modular coding | .jxl | D □ · E □ | A | Includes lossless integer coding; precision/channels and transforms need their own samples. [jpegxl](sources.md#jpegxl) | — |
| <a id="jxl-vardct"></a>`jxl-vardct` | JPEG XL — Part 1 VarDCT coding | .jxl | D □ · E □ | A | [jpegxl](sources.md#jpegxl) | — |
| <a id="jxl-raw"></a>`jxl-raw` | JPEG XL — Raw codestream representation | .jxl | D □ · E □ | A | Distinct from the Part 2 boxed container. [jpegxl](sources.md#jpegxl) | — |
| <a id="jxl-jpeg-reconstruction"></a>`jxl-jpeg-reconstruction` | JPEG XL — Reversible JPEG recompression | .jxl | D □ · E □ | B | Verify exact reconstruction of the original supported JPEG representation. [jpegxl](sources.md#jpegxl) | — |
| <a id="jxl-animation"></a>`jxl-animation` | JPEG XL — Animation and frame composition | .jxl | D □ · E □ | B | [jpegxl](sources.md#jpegxl) | — |
| <a id="jxl-extra"></a>`jxl-extra` | JPEG XL — HDR, floating-point and extra channels | .jxl | D □ · E □ | B | [jpegxl](sources.md#jpegxl) | — |

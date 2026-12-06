# AV1, AV2 and VPx video

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#av1-av2-and-vpx-video)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="vp8"></a>`vp8` | VP8 — Video bitstream | .ivf | D ◐ · E □ | A | Managed key/inter decoding shares VP8 kernels with WebP; WebM/Matroska mapping and direct coded packets are supported; IVF container parsing remains open. [webm](sources.md#webm) | [vp8-decode-dash-webm](../performance/video-vpx.md#vp8-decode-dash-webm), [vp8-encode-video](../performance/video-encoding.md#vp8-encode-video) |
| <a id="vp9-p0"></a>`vp9-p0` | VP9 — Profile 0, 8-bit 4:2:0 | .ivf | D ◐ · E □ | A | Managed profile 0 video decoding, references, tiles and WebM/Matroska mapping; IVF framing remains separate. [API](../vp9.md). [webm](sources.md#webm) | [VP8 and VP9 decoding performance (3)](../performance/video-vpx.md#vp9-decode-profile0), [vp9-encode-profile0](../performance/video-encoding.md#vp9-encode-profile0) |
| <a id="vp9-p1"></a>`vp9-p1` | VP9 — Profile 1, 8-bit other sampling | .ivf | D ◐ · E □ | B | Managed profile 1 decoding with native 4:2:2/4:4:0/4:4:4/GBR sampling. [API](../vp9.md). [webm](sources.md#webm) | [VP8 and VP9 decoding performance (5)](../performance/video-vpx.md#vp9-decode-fate-p1-yuv422), [vp9-encode-profile1](../performance/video-encoding.md#vp9-encode-profile1) |
| <a id="vp9-p2"></a>`vp9-p2` | VP9 — Profile 2, 10/12-bit 4:2:0 | .ivf | D ◐ · E □ | A | Managed profile 2 decoding with native 10/12-bit planes. [API](../vp9.md). [webm](sources.md#webm) | [VP8 and VP9 decoding performance (3)](../performance/video-vpx.md#vp9-decode-fate-p2-10bit-yuv420), [vp9-encode-profile2](../performance/video-encoding.md#vp9-encode-profile2) |
| <a id="vp9-p3"></a>`vp9-p3` | VP9 — Profile 3, 10/12-bit other sampling | .ivf | D ◐ · E □ | B | Managed profile 3 decoding with native high precision and sampling. [API](../vp9.md). [webm](sources.md#webm) | [VP8 and VP9 decoding performance (7)](../performance/video-vpx.md#vp9-decode-fate-p3-10bit-yuv422), [vp9-encode-profile3](../performance/video-encoding.md#vp9-encode-profile3) |
| <a id="av1-main"></a>`av1-main` | AV1 — Main profile | .obu .ivf | D ◐ · E □ | A | 8-bit and 10-bit Main intra/inter decoding and indexed MP4/Matroska seeking. [API](../../src/Mediana.Codecs.Av1/README.md). [av1](sources.md#av1) | [AV1 Main decoding performance (13)](../performance/video-av1.md#av1-decode-foreman-main8), [Video encoding and transcoding performance (2)](../performance/video-encoding.md#av1-encode-foreman-main8) |
| <a id="av1-high"></a>`av1-high` | AV1 — High profile | .obu .ivf | D □ · E □ | B | [av1](sources.md#av1) | [av1-decode-high](../performance/video-av1-profiles.md#av1-decode-high) |
| <a id="av1-professional"></a>`av1-professional` | AV1 — Professional profile | .obu .ivf | D ◐ · E □ | B | Decode twelve-bit 4:2:0 and monochrome at eight, ten and twelve bits. 4:2:2, 4:4:4 and RGB remain open. [av1](sources.md#av1) | [AV1 High, Professional and scalable decoding performance (4)](../performance/video-av1-profiles.md#av1-decode-professional) |
| <a id="av1-scalable"></a>`av1-scalable` | AV1 — Operating points and scalable streams | .obu .ivf | D ◐ · E □ | B | Film grain, super-resolution and temporal/spatial layers need explicit tool coverage. [av1](sources.md#av1) | [AV1 High, Professional and scalable decoding performance (4)](../performance/video-av1-profiles.md#av1-decode-argon-nonbase-point) |
| <a id="av2"></a>`av2` | AV2 — Versioned AOM bitstream | .obu | D □ · E □ | C | Pin the published bitstream revision and profile before implementation. [av2](sources.md#av2) | — |
| <a id="vp6"></a>`vp6` | VP6 — Legacy web video | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="vp7"></a>`vp7` | VP7 — Legacy video | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |

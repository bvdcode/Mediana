# MPEG and other inter-frame video

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#mpeg-and-other-inter-frame-video)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="mpeg1-video"></a>`mpeg1-video` | MPEG-1 Video — ISO/IEC 11172-2 | .m1v .mpg .ts | D ◐ · E □ | B | Managed 4:2:0 I/P/B decoding with presentation reordering and time-based frame selection. [mpeg-video](sources.md#mpeg-video) | — |
| <a id="mpeg2-main"></a>`mpeg2-main` | MPEG-2 Video — Simple/Main profiles | .m2v .mpg | D ◐ · E □ | B | Managed 4:2:0 frame-picture and field-picture decoding with interlaced display cadence. [mpeg-video](sources.md#mpeg-video) | [MPEG-1, MPEG-2 and MPEG-4 Visual decoding performance (7)](../performance/video-mpeg.md#mpeg2-decode-video), [mpeg2-encode-video](../performance/video-encoding.md#mpeg2-encode-video) |
| <a id="mpeg2-422"></a>`mpeg2-422` | MPEG-2 Video — 4:2:2 profile | .m2v .ts | D ◐ · E □ | C | Managed 4:2:2 frame-picture and field-picture decoding with interlaced display cadence. [mpeg-video](sources.md#mpeg-video) | [MPEG-1, MPEG-2 and MPEG-4 Visual decoding performance (2)](../performance/video-mpeg.md#mpeg2-decode-fate-422), [mpeg2-encode-422](../performance/video-encoding.md#mpeg2-encode-422) |
| <a id="mpeg2-high"></a>`mpeg2-high` | MPEG-2 Video — High / scalable profiles | .m2v | D □ · E □ | C | [mpeg-video](sources.md#mpeg-video) | — |
| <a id="mpeg4-simple"></a>`mpeg4-simple` | MPEG-4 Visual — Simple profile | .m4v | D ◐ · E □ | B | Managed progressive I/P decoding, spatial prediction, resynchronization and AVI/MP4 mappings. [API](../mpeg4-visual.md). [mpeg-video](sources.md#mpeg-video) | [MPEG-1, MPEG-2 and MPEG-4 Visual decoding performance (3)](../performance/video-mpeg.md#mpeg4-visual-decode-avi-ogg) |
| <a id="mpeg4-asp"></a>`mpeg4-asp` | MPEG-4 Visual — Advanced Simple profile | .m4v | D ◐ · E □ | B | Managed progressive I/P/B/S, quarter-pixel motion and rectangular GMC with up to three points. Interlace and static sprites remain open. [API](../mpeg4-visual.md). [mpeg-video](sources.md#mpeg-video) | [MPEG-1, MPEG-2 and MPEG-4 Visual decoding performance (9)](../performance/video-mpeg.md#mpeg4-visual-decode-avi), [mpeg4-visual-encode-video](../performance/video-encoding.md#mpeg4-visual-encode-video) |
| <a id="msmpeg4-v3"></a>`msmpeg4-v3` | Microsoft MPEG-4 — v3 (MP43 / DIV3) | .avi | D ◐ · E □ | B | Managed I/P decoding and indexed AVI seeking. [API](../mpeg4-visual.md#microsoft-mpeg-4-v3-and-wmv2). [discovery](sources.md#discovery) | — |
| <a id="h261"></a>`h261` | H.261 — Video coding | .h261 | D □ · E □ | C | [itu-video](sources.md#itu-video) | — |
| <a id="h263"></a>`h263` | H.263 — Baseline | .h263 | D □ · E □ | C | [itu-video](sources.md#itu-video) | — |
| <a id="h263-extensions"></a>`h263-extensions` | H.263 — Annex extensions / H.263+ | .h263 | D □ · E □ | C | [itu-video](sources.md#itu-video) | — |
| <a id="theora"></a>`theora` | Theora — Video coding | .ogv | D ◐ · E □ | B | Managed Theora 3.2, native 4:2:0/4:2:2/4:4:4 planes and indexed Ogg mapping. [API](../theora.md). [theora](sources.md#theora) | [HEVC and other video decoding performance (2)](../performance/video.md#theora-decode-video), [theora-encode-video](../performance/video-encoding.md#theora-encode-video) |
| <a id="vc1"></a>`vc1` | VC-1 — Simple/Main/Advanced profiles | — | D □ · E □ | C | Select the SMPTE 421M revision and transport mappings before implementation. [discovery](sources.md#discovery) | — |
| <a id="wmv-legacy"></a>`wmv-legacy` | Windows Media Video — WMV1 and earlier revisions | — | D □ · E □ | C | Split concrete bitstream revisions when scoped. [discovery](sources.md#discovery) | — |
| <a id="wmv2"></a>`wmv2` | Windows Media Video — WMV2 (Windows Media Video 8) | .avi | D ◐ · E □ | B | Managed I/P decoding and indexed AVI seeking. IntraX8 is unsupported. [API](../mpeg4-visual.md#microsoft-mpeg-4-v3-and-wmv2). [discovery](sources.md#discovery) | — |
| <a id="avs-family"></a>`avs-family` | AVS — AVS1 / AVS2 / AVS3 families | — | D □ · E □ | C | These are separate standards; split them before implementation. [discovery](sources.md#discovery) | — |

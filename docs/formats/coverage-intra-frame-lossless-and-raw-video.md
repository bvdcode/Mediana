# Intra-frame, lossless and raw video

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#intra-frame-lossless-and-raw-video)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="prores-422"></a>`prores-422` | ProRes — 422 Proxy/LT/standard/HQ | — | D ◐ · E ◐ | B | Managed 10-bit progressive and field-interleaved decoding and progressive Standard encoding. [API](../prores.md). [prores](sources.md#prores) | [Intra-frame video decoding performance (7)](../performance/video-intra.md#prores-decode-422), [Video encoding and transcoding performance (4)](../performance/video-encoding.md#prores-encode-422) |
| <a id="prores-4444"></a>`prores-4444` | ProRes — 4444 / 4444 XQ with alpha | — | D ◐ · E □ | B | [prores](sources.md#prores) | — |
| <a id="dnxhd"></a>`dnxhd` | DNxHD — HD editing profiles | — | D □ · E □ | C | [mxf](sources.md#mxf), [discovery](sources.md#discovery) | — |
| <a id="dnxhr"></a>`dnxhr` | DNxHR — Resolution-independent profiles | — | D □ · E □ | C | [mxf](sources.md#mxf), [discovery](sources.md#discovery) | — |
| <a id="dv"></a>`dv` | DV — DV25 / DV50 / DV100 | .avi | D ◐ · E □ | C | Managed 625/50 and 525/60 DV25 Type-2 AVI decoding and indexed seeking. [API](../dv.md). [discovery](sources.md#discovery) | [dv-decode-dv25](../performance/video-intra.md#dv-decode-dv25), [dv-encode-dv25](../performance/video-encoding.md#dv-encode-dv25) |
| <a id="ffv1-v1"></a>`ffv1-v1` | FFV1 — Version 1 archival coding | — | D ◐ · E □ | B | [ffv1](sources.md#ffv1) | — |
| <a id="ffv1-v3"></a>`ffv1-v3` | FFV1 — Version 3, slices and integrity checks | — | D ◐ · E ◐ | B | Managed 8-bit planar YUV decoding and progressive intra-only encoding with checksummed slices. [API](../matroska-ebml.md#ffv1-video). [ffv1](sources.md#ffv1) | [Intra-frame video decoding performance (20)](../performance/video-intra.md#ffv1-decode-v3), [Video encoding and transcoding performance (10)](../performance/video-encoding.md#ffv1-encode-v3) |
| <a id="huffyuv"></a>`huffyuv` | HuffYUV — Lossless video | — | D ◐ · E □ | C | Classic 1.x and 2.x AVI decoding with 8-bit 4:2:2, RGB and RGBA. [API](../huffyuv.md). [discovery](sources.md#discovery) | [Intra-frame video decoding performance (8)](../performance/video-intra.md#huffyuv-decode-yuv-v1) |
| <a id="utvideo"></a>`utvideo` | Ut Video — Lossless video families | — | D ◐ · E □ | C | Classic 8-bit Huffman-coded AVI decoding with YUV 4:2:0, 4:2:2 and 4:4:4, GBR and straight alpha. [API](../ut-video.md). [discovery](sources.md#discovery) | [Intra-frame video decoding performance (12)](../performance/video-intra.md#utvideo-decode-xiph-aerial) |
| <a id="ffvhuff"></a>`ffvhuff` | FFVHUFF — HuffYUV-derived lossless video | — | D ◐ · E □ | C | Interleaved and planar AVI and VFW Matroska decoding with native sample precision, optional alpha and indexed seeking. [API](../huffyuv.md#ffvhuff-decoding). [ffvhuff](sources.md#ffvhuff) | [Intra-frame video decoding performance (10)](../performance/video-intra.md#ffvhuff-decode-fate-sample-vitc) |
| <a id="lagarith"></a>`lagarith` | Lagarith — Lossless AVI video | — | D ◐ · E □ | C | Eight-bit GBR, alpha, YUV 4:2:2 and 4:2:0 decoding with indexed AVI access. [API](../lagarith.md). [discovery](sources.md#discovery) | [Intra-frame video decoding performance (12)](../performance/video-intra.md#lagarith-decode-fate-solid-rgb) |
| <a id="mjpeg"></a>`mjpeg` | Motion JPEG — Independently JPEG-coded video frames | — | D ◐ · E ◐ | B | Self-contained JPEG and OpenDML AVI1 baseline frames or field pairs. Progressive baseline encoding from straight RGB and full-range JFIF components. [API](../mjpeg.md). [jpeg](sources.md#jpeg), [mpeg-video](sources.md#mpeg-video) | [Intra-frame video decoding performance (6)](../performance/video-intra.md#mjpeg-decode-avi), [Video encoding and transcoding performance (4)](../performance/video-encoding.md#mjpeg-encode-video) |
| <a id="mjpeg2000"></a>`mjpeg2000` | Motion JPEG 2000 — Independently JPEG 2000-coded frames | — | D □ · E □ | C | [jpeg2000](sources.md#jpeg2000) | — |
| <a id="vc2"></a>`vc2` | VC-2 / Dirac — Wavelet video | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="cineform"></a>`cineform` | CineForm — Wavelet editing codec | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="rawvideo"></a>`rawvideo` | Raw video — Uncompressed frame sequences | — | D □ · E □ | B | Pixel-layout rows define exact bytes; video timing still comes from a container or explicit options. [gpu-textures](sources.md#gpu-textures) | — |

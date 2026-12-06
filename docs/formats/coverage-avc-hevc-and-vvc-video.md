# AVC, HEVC and VVC video

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#avc-hevc-and-vvc-video)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="avc-constrained-baseline"></a>`avc-constrained-baseline` | H.264 / AVC — Constrained Baseline | .h264 .264 | D ◐ · E ◐ | A | Current decoder subset and fixed-QP I/P encoder; complete profile coverage remains open. [h264](sources.md#h264) | [Video encoding and transcoding performance (4)](../performance/video-encoding.md#avc-transcode-30m) |
| <a id="avc-baseline"></a>`avc-baseline` | H.264 / AVC — Baseline | .h264 .264 | D ◐ · E □ | A | Includes tools beyond the constrained profile; do not inherit its completion. [h264](sources.md#h264) | — |
| <a id="avc-main"></a>`avc-main` | H.264 / AVC — Main | .h264 .264 | D ◐ · E ◐ | A | CABAC/CAVLC I/P/B decoding, CABAC I/P encoding and optional single non-reference B pictures. [API](../video-guide.md). [h264](sources.md#h264) | [Streaming performance for ordinary workloads (4)](../performance/streaming.md#hls-cold-transcode-scaled-720p), [Streaming performance for heavy workloads (14)](../performance/streaming-heavy.md#hls-cold-transcode-cuts-1080p), [Streaming optimization measurements (16)](../performance/streaming-optimizations.md#hls-cavlc-grouped-decode-1280x720), [H.264, HEVC and other video decoding performance (3)](../performance/video.md#avc-decode-december), [Video encoding and transcoding performance (2)](../performance/video-encoding.md#avc-cabac-encode-december) |
| <a id="avc-extended"></a>`avc-extended` | H.264 / AVC — Extended | .h264 .264 | D □ · E □ | B | [h264](sources.md#h264) | — |
| <a id="avc-high"></a>`avc-high` | H.264 / AVC — High | .h264 .264 | D ◐ · E ◐ | A | Progressive 8-bit 4:2:0 decoding supports flat defaults and custom scaling lists. CABAC encoding supports adaptive 8×8 luma transforms on non-reference B pictures. [API](../h264-encoding.md). [h264](sources.md#h264) | [Streaming performance for ordinary workloads (4)](../performance/streaming.md#hls-combined-x264-synthetic-720p), [Streaming performance for heavy workloads (3)](../performance/streaming-heavy.md#hls-cold-transcode-portrait-adaptive-b-1080x1920-ecores), [Streaming optimization measurements (17)](../performance/streaming-optimizations.md#hls-adaptive-b-offset-5-1280x720), [Video encoding and transcoding performance (4)](../performance/video-encoding.md#avc-fast-cabac-adaptive-b-30m) |
| <a id="avc-high10"></a>`avc-high10` | H.264 / AVC — High 10 / High 10 Intra | .h264 .264 | D ◐ · E □ | B | 10-bit 4:2:0 CABAC/CAVLC I/P/B decoding with SPS/PPS scaling lists. [API](../h264-high10.md). [h264](sources.md#h264) | — |
| <a id="avc-high422"></a>`avc-high422` | H.264 / AVC — High 4:2:2 / High 4:2:2 Intra | .h264 .264 | D ◐ · E □ | B | 8-bit and 10-bit CABAC/CAVLC I/P/B decoding with SPS/PPS scaling lists. [API](../h264-chroma-422.md). [h264](sources.md#h264) | — |
| <a id="avc-high444"></a>`avc-high444` | H.264 / AVC — High 4:4:4 Predictive / Intra | .h264 .264 | D ◐ · E □ | B | 8/10-bit YUV and RGB CABAC/CAVLC I/P/B and MBAFF decoding with SPS/PPS scaling lists. Separate planes and transform bypass remain open. [API](../h264-chroma-444.md). [h264](sources.md#h264) | — |
| <a id="avc-cavlc444"></a>`avc-cavlc444` | H.264 / AVC — CAVLC 4:4:4 Intra | .h264 .264 | D □ · E □ | C | [h264](sources.md#h264) | — |
| <a id="avc-interlaced"></a>`avc-interlaced` | H.264 / AVC — Field pictures / PAFF / MBAFF | .h264 .264 | D □ · E □ | B | Tool-specific coverage across applicable profiles. [h264](sources.md#h264) | — |
| <a id="avc-svc"></a>`avc-svc` | H.264 / AVC — Scalable extension profiles | .h264 | D □ · E □ | C | [h264](sources.md#h264) | — |
| <a id="avc-mvc"></a>`avc-mvc` | H.264 / AVC — Multiview / stereo extension profiles | .h264 | D □ · E □ | C | [h264](sources.md#h264) | — |
| <a id="avc-3d"></a>`avc-3d` | H.264 / AVC — Depth and 3D extensions | .h264 | D □ · E □ | C | [h264](sources.md#h264) | — |
| <a id="hevc-main"></a>`hevc-main` | H.265 / HEVC — Main, 8-bit 4:2:0 video | .h265 .hevc | D ◐ · E □ | A | 8-bit Main I/P/B decoding and indexed video seeking. [API](../hevc-decoding.md). [h265](sources.md#h265) | [hevc-decode-main](../performance/video.md#hevc-decode-main), [hevc-encode-main](../performance/video-encoding.md#hevc-encode-main) |
| <a id="hevc-main10"></a>`hevc-main10` | H.265 / HEVC — Main 10 | .h265 .hevc | D ◐ · E □ | A | 10-bit Main10 I/P/B decoding and indexed video seeking. [API](../hevc-decoding.md). [h265](sources.md#h265) | [H.264, HEVC and other video decoding performance (2)](../performance/video.md#hevc-decode-main10) |
| <a id="hevc-main-still"></a>`hevc-main-still` | H.265 / HEVC — Main Still Picture | .h265 .hevc | D □ · E □ | B | Current HEIC intra path provides a subset; standalone video-codec integration remains open. [h265](sources.md#h265) | — |
| <a id="hevc-rext"></a>`hevc-rext` | H.265 / HEVC — Range extensions / 12-bit / 4:2:2 / 4:4:4 | .h265 .hevc | D □ · E □ | B | Split concrete RExt profiles when selecting implementation work. [h265](sources.md#h265) | — |
| <a id="hevc-scc"></a>`hevc-scc` | H.265 / HEVC — Screen-content extensions | .h265 .hevc | D □ · E □ | B | [h265](sources.md#h265) | — |
| <a id="hevc-shvc"></a>`hevc-shvc` | H.265 / HEVC — Scalable extensions | .h265 .hevc | D □ · E □ | C | [h265](sources.md#h265) | — |
| <a id="hevc-multiview"></a>`hevc-multiview` | H.265 / HEVC — Multiview / 3D extensions | .h265 .hevc | D □ · E □ | C | [h265](sources.md#h265) | — |
| <a id="vvc-main10"></a>`vvc-main10` | H.266 / VVC — Main 10 | .h266 .vvc | D □ · E □ | B | [h266](sources.md#h266) | — |
| <a id="vvc-main444"></a>`vvc-main444` | H.266 / VVC — Main 10 4:4:4 | .h266 .vvc | D □ · E □ | C | [h266](sources.md#h266) | — |
| <a id="vvc-multilayer"></a>`vvc-multilayer` | H.266 / VVC — Multilayer and still-picture profiles | .h266 .vvc | D □ · E □ | C | Split the selected profiles before implementation. [h266](sources.md#h266) | — |

# Elementary streams and packet representations

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#elementary-streams-and-packet-representations)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="avc-annexb"></a>`avc-annexb` | AVC — Annex B byte stream | .h264 .264 | R ◐ · W ◐ | A | Reads forward-only elementary streams and assembles access units from byte fragments or MPEG-TS PES payloads. Elementary streams have no container clock. [Verification](../performance/results/2026-12-06-avc-itu/README.md). [h264](sources.md#h264) | [H.264 Annex B decoding performance (22)](../performance/video-avc-annexb.md#avc-decode-itu-access-delimiters) |
| <a id="avc-length"></a>`avc-length` | AVC — Length-prefixed NAL units / avcC | .avc | R ◐ · W ◐ | A | Configuration and packet syntax already shared by container and codec modules. [h264](sources.md#h264), [iso-bmff](sources.md#iso-bmff) | — |
| <a id="hevc-annexb"></a>`hevc-annexb` | HEVC — Annex B byte stream | .h265 .265 .hevc | R ◐ · W □ | B | Forward-only elementary reading and single-layer access-unit assembly. [Verification](../performance/results/2026-12-10-hevc-annexb/README.md). [h265](sources.md#h265) | [HEVC and other video decoding performance (12)](../performance/video.md#hevc-annexb-decode-itu-main10-pcm) |
| <a id="hevc-length"></a>`hevc-length` | HEVC — Length-prefixed NAL units / hvcC | .hevc | R ◐ · W □ | B | Reads HEVC configuration and complete access units carried by MP4 and Matroska. [API](../hevc-decoding.md). [h265](sources.md#h265), [iso-bmff](sources.md#iso-bmff) | — |
| <a id="vvc-annexb"></a>`vvc-annexb` | VVC — Annex B byte stream | .h266 .266 .vvc | R □ · W □ | C | [h266](sources.md#h266) | — |
| <a id="av1-obu"></a>`av1-obu` | AV1 — Low-overhead OBU stream | .obu | R ◐ · W □ | A | Forward-only read of sized OBUs grouped by temporal delimiters. [API](../av1-container-mapping.md#elementary-av1). [av1](sources.md#av1) | [av1-obu-read](../performance/containers.md#av1-obu-read), [AV1 Main decoding performance (3)](../performance/video-av1.md#av1-decode-obu-uvg-bosphorus), [AV1 High, Professional and scalable decoding performance (9)](../performance/video-av1-profiles.md#av1-decode-high) |
| <a id="av1-annexb"></a>`av1-annexb` | AV1 — Annex B framing | .av1 | R ◐ · W □ | B | [av1](sources.md#av1) | [av1-annexb-read](../performance/containers.md#av1-annexb-read), [AV1 Main decoding performance (3)](../performance/video-av1.md#av1-decode-argon-annexb-main10), [AV1 High, Professional and scalable decoding performance (5)](../performance/video-av1-profiles.md#av1-decode-argon-professional-420-12) |
| <a id="mpeg2-elementary"></a>`mpeg2-elementary` | MPEG-2 Video — H.262 elementary byte stream | .m2v | R ◐ · W □ | B | Recognizes the opening sequence and exposes forward-only byte fragments with no packet timestamps. [mpeg-video](sources.md#mpeg-video) | [MPEG-1, MPEG-2 and MPEG-4 Visual decoding performance (4)](../performance/video-mpeg.md#mpeg2-es-decode-aerial) |
| <a id="ivf"></a>`ivf` | IVF — Framed VP8/VP9/AV1 video | .ivf | R □ · W □ | B | [webm](sources.md#webm), [discovery](sources.md#discovery) | [ivf-read-video](../performance/containers.md#ivf-read-video) |
| <a id="aac-adts"></a>`aac-adts` | AAC — ADTS framing | .aac .adts | R ◐ · W ◐ | A | Standalone single-block streaming reader; CRC verification and multiple-block separation remain open. [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-adif"></a>`aac-adif` | AAC — ADIF framing | .aac | R □ · W □ | C | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-latm"></a>`aac-latm` | AAC — LATM / LOAS framing | .latm .loas | R □ · W □ | B | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-asc"></a>`aac-asc` | AAC — Raw access units / AudioSpecificConfig | — | R ◐ · W ◐ | A | Already used for MP4 AAC and AAC encoding; transport boundaries remain explicit. [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="ac3-framing"></a>`ac3-framing` | AC-3 / E-AC-3 — Syncframe streams | .ac3 .eac3 | R ◐ · W □ | B | Indexed raw syncframes and E-AC-3 frame sets with opening channel metadata and sample-accurate seeking. [API](../../src/Mediana.Containers.Ac3/README.md). [etsi-audio](sources.md#etsi-audio) | [Audio codec and processing performance (8)](../performance/audio.md#ac3-decode-track) |
| <a id="dts-framing"></a>`dts-framing` | DTS — Core / extension stream framing | .dts | R □ · W □ | C | [discovery](sources.md#discovery) | — |
| <a id="y4m"></a>`y4m` | YUV4MPEG2 — Frame stream with explicit geometry | .y4m | R □ · W □ | B | [discovery](sources.md#discovery) | — |

# Elementary streams and packet representations

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#elementary-streams-and-packet-representations)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="avc-annexb"></a>`avc-annexb` | AVC — Annex B byte stream | .h264 .264 | R ◐ · W ◐ | A | Video decoding assembles access units from MPEG-TS PES payloads. [h264](sources.md#h264) | — |
| <a id="avc-length"></a>`avc-length` | AVC — Length-prefixed NAL units / avcC | .avc | R ◐ · W ◐ | A | Configuration and packet syntax already shared by container and codec modules. [h264](sources.md#h264), [iso-bmff](sources.md#iso-bmff) | — |
| <a id="hevc-annexb"></a>`hevc-annexb` | HEVC — Annex B byte stream | .h265 .265 .hevc | R □ · W □ | B | [h265](sources.md#h265) | — |
| <a id="hevc-length"></a>`hevc-length` | HEVC — Length-prefixed NAL units / hvcC | .hevc | R □ · W □ | B | HEIC configuration parsing is not a complete video elementary-stream reader. [h265](sources.md#h265), [iso-bmff](sources.md#iso-bmff) | — |
| <a id="vvc-annexb"></a>`vvc-annexb` | VVC — Annex B byte stream | .h266 .266 .vvc | R □ · W □ | C | [h266](sources.md#h266) | — |
| <a id="av1-obu"></a>`av1-obu` | AV1 — Low-overhead OBU stream | .obu | R □ · W □ | A | [av1](sources.md#av1) | [av1-obu-read](../performance/containers.md#av1-obu-read) |
| <a id="av1-annexb"></a>`av1-annexb` | AV1 — Annex B framing | .av1 | R □ · W □ | B | [av1](sources.md#av1) | [av1-annexb-read](../performance/containers.md#av1-annexb-read) |
| <a id="mpeg2-elementary"></a>`mpeg2-elementary` | MPEG-2 Video — H.262 elementary byte stream | .m2v | R ◐ · W □ | B | Recognizes the opening sequence and exposes forward-only byte fragments with no packet timestamps. [mpeg-video](sources.md#mpeg-video) | [mpeg2-es-decode-aerial](../performance/video-mpeg.md#mpeg2-es-decode-aerial), [mpeg2-es-decode-fate-tcela](../performance/video-mpeg.md#mpeg2-es-decode-fate-tcela), [mpeg2-es-decode-fate-hhi-fields](../performance/video-mpeg.md#mpeg2-es-decode-fate-hhi-fields), [mpeg2-es-decode-fate-sony-fields](../performance/video-mpeg.md#mpeg2-es-decode-fate-sony-fields) |
| <a id="ivf"></a>`ivf` | IVF — Framed VP8/VP9/AV1 video | .ivf | R □ · W □ | B | [webm](sources.md#webm), [discovery](sources.md#discovery) | [ivf-read-video](../performance/containers.md#ivf-read-video) |
| <a id="aac-adts"></a>`aac-adts` | AAC — ADTS framing | .aac .adts | R ◐ · W ◐ | A | Standalone single-block streaming reader; CRC verification and multiple-block separation remain open. [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-adif"></a>`aac-adif` | AAC — ADIF framing | .aac | R □ · W □ | C | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-latm"></a>`aac-latm` | AAC — LATM / LOAS framing | .latm .loas | R □ · W □ | B | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-asc"></a>`aac-asc` | AAC — Raw access units / AudioSpecificConfig | — | R ◐ · W ◐ | A | Already used for MP4 AAC and AAC encoding; transport boundaries remain explicit. [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="ac3-framing"></a>`ac3-framing` | AC-3 / E-AC-3 — Syncframe streams | .ac3 .eac3 | R ◐ · W □ | B | Indexed raw syncframes and E-AC-3 frame sets with opening channel metadata and sample-accurate seeking. [API](../../src/Mediana.Containers.Ac3/README.md). [etsi-audio](sources.md#etsi-audio) | [ac3-decode-track](../performance/audio.md#ac3-decode-track), [ac3-decode-fate-quad](../performance/audio.md#ac3-decode-fate-quad), [ac3-decode-samples-51](../performance/audio.md#ac3-decode-samples-51), [eac3-decode-track](../performance/audio.md#eac3-decode-track), [eac3-decode-fate-spx-stereo](../performance/audio.md#eac3-decode-fate-spx-stereo), [eac3-decode-fate-spx-51](../performance/audio.md#eac3-decode-fate-spx-51), [eac3-decode-fate-mixed-71](../performance/audio.md#eac3-decode-fate-mixed-71), [eac3-decode-samples-51](../performance/audio.md#eac3-decode-samples-51) |
| <a id="dts-framing"></a>`dts-framing` | DTS — Core / extension stream framing | .dts | R □ · W □ | C | [discovery](sources.md#discovery) | — |
| <a id="y4m"></a>`y4m` | YUV4MPEG2 — Frame stream with explicit geometry | .y4m | R □ · W □ | B | [discovery](sources.md#discovery) | — |

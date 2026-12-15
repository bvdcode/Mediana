# MPEG audio

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#mpeg-audio)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="mp1"></a>`mp1` | MPEG Audio — MPEG-1/2 Layer I | .mp1 | D □ · E □ | B | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="mp2"></a>`mp2` | MPEG Audio — MPEG-1/2 Layer II | .mp2 .mpg .ts | D ◐ · E □ | B | Managed indexed-bitrate decoding with CRC and joint stereo. Raw streams support indexed seeking with synthesis preroll. [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="mp3-mpeg1"></a>`mp3-mpeg1` | MP3 — MPEG-1 Layer III | .mp3 | D ◐ · E □ | A | Decoder covers mono/stereo/joint stereo; managed mono/stereo Layer III encoding and MP3 file output. [mpeg-audio](sources.md#mpeg-audio) | [Audio codec and processing performance (2)](../performance/audio.md#mp3-long) |
| <a id="mp3-mpeg2"></a>`mp3-mpeg2` | MP3 — MPEG-2 Layer III lower sampling rates | .mp3 | D ◐ · E □ | A | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="mp3-mpeg25"></a>`mp3-mpeg25` | MP3 — MPEG-2.5 Layer III extension | .mp3 | D ◐ · E □ | B | Widely used non-ISO extension; track it separately from MPEG-2. [mpeg-audio](sources.md#mpeg-audio), [discovery](sources.md#discovery) | — |
| <a id="aac-lc"></a>`aac-lc` | AAC — Low Complexity, 1024/960-sample modes | — | D ◐ · E ◐ | A | Decodes 1024-sample AAC-LC with channel configurations 1–7 and encodes 1024-sample mono/stereo AAC-LC. [mpeg-audio](sources.md#mpeg-audio) | [aac-multichannel](../performance/audio.md#aac-multichannel) |
| <a id="aac-main"></a>`aac-main` | AAC — Main object type | — | D □ · E □ | C | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-ssr"></a>`aac-ssr` | AAC — Scalable Sample Rate | — | D □ · E □ | C | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-ltp"></a>`aac-ltp` | AAC — Long Term Prediction | — | D □ · E □ | C | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="heaac-v1"></a>`heaac-v1` | HE-AAC — AAC-LC plus SBR | — | D ◐ · E □ | A | Mono and stereo decoding with full-rate or single-rate synthesis and indexed recovery. [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="heaac-v2"></a>`heaac-v2` | HE-AAC v2 — SBR plus Parametric Stereo | — | D ◐ · E □ | A | Parametric stereo decoding with phase processing and 20 or 34 stereo bands. [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-ld"></a>`aac-ld` | AAC-LD — Low Delay | — | D □ · E □ | B | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-eld"></a>`aac-eld` | AAC-ELD — Enhanced Low Delay | — | D □ · E □ | B | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="usac"></a>`usac` | USAC / xHE-AAC — Unified speech and audio coding | — | D □ · E □ | B | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="mpeg-surround"></a>`mpeg-surround` | MPEG Surround — Spatial audio coding extension | — | D □ · E □ | C | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="mpegh-audio"></a>`mpegh-audio` | MPEG-H 3D Audio — Channel/object/scene-based audio | — | D □ · E □ | C | [mpeg-audio](sources.md#mpeg-audio) | — |

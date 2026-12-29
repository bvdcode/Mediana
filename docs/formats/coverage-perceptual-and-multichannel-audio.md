# Perceptual and multichannel audio

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#perceptual-and-multichannel-audio)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="opus-silk"></a>`opus-silk` | Opus — SILK speech mode | — | D ◐ · E □ | A | Public managed decoder covers SILK speech, DTX and mode transitions with independent PCM references; explicit loss/FEC APIs remain separate. [opus](sources.md#opus) | [Audio codec and processing performance (2)](../performance/audio.md#opus-decode-silk-ogg) |
| <a id="opus-celt"></a>`opus-celt` | Opus — CELT transform mode | — | D ◐ · E □ | A | Public managed 48 kHz Float32 decoding covers CELT, transitions and retained-state recovery with independent libopus references. [opus](sources.md#opus) | [Audio codec and processing performance (2)](../performance/audio.md#opus-decode-ogg) |
| <a id="opus-hybrid"></a>`opus-hybrid` | Opus — Hybrid and mode transitions | — | D ◐ · E □ | A | Public managed decoder reconstructs hybrid frames and mode transitions, including redundancy and missing transition intervals; independent references cover the implemented scope. [opus](sources.md#opus) | [Audio codec and processing performance (2)](../performance/audio.md#opus-decode-hybrid-ogg) |
| <a id="opus-multistream"></a>`opus-multistream` | Opus — Multistream and channel mappings | — | D ◐ · E □ | B | Public decoder supports channel mapping families 0, 1 and 255, including duplicate/silent channels; other families and ambisonics remain separate. [opus](sources.md#opus) | — |
| <a id="vorbis"></a>`vorbis` | Vorbis — Vorbis I mono/stereo/multichannel | — | D ◐ · E □ | A | [vorbis](sources.md#vorbis) | [Audio codec and processing performance (4)](../performance/audio.md#vorbis-decode-ogg) |
| <a id="ac3"></a>`ac3` | AC-3 — Dolby Digital | — | D ◐ · E □ | B | Float32 PCM decoding for the base channel modes and optional LFE at 32/44.1/48 kHz. [API](../../src/Mediana.Codecs.Ac3/README.md). [etsi-audio](sources.md#etsi-audio) | [Audio codec and processing performance (4)](../performance/audio.md#ac3-decode-track) |
| <a id="eac3"></a>`eac3` | E-AC-3 — Dolby Digital Plus | — | D ◐ · E □ | B | Single programme with an AC-3 or E-AC-3 main and dependent channels. Output uses up to 16 channels of Float32 PCM. [API](../../src/Mediana.Codecs.Ac3/README.md). [etsi-audio](sources.md#etsi-audio) | [Audio codec and processing performance (6)](../performance/audio.md#eac3-decode-track) |
| <a id="dts-core"></a>`dts-core` | DTS — Core coding | — | D ◐ · E □ | B | [discovery](sources.md#discovery) | [Audio codec and processing performance (3)](../performance/audio.md#dts-decode-mkv) |
| <a id="dts-hd"></a>`dts-hd` | DTS-HD — High-resolution / lossless extensions | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="wma"></a>`wma` | Windows Media Audio — Standard coding revisions | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="wma-pro"></a>`wma-pro` | Windows Media Audio — Professional coding | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |

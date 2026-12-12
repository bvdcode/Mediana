# Audio containers

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#audio-containers)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="wave-riff"></a>`wave-riff` | WAVE — RIFF little-endian PCM / float | .wav .wave | R ◐ · W ◐ | A | Reader and writer exist; supported sample representations differ by direction. [riff](sources.md#riff) | — |
| <a id="wave-extensible"></a>`wave-extensible` | WAVE — WAVE_FORMAT_EXTENSIBLE | .wav .wave | R ◐ · W ◐ | A | Channel masks, valid bits and subformat GUIDs require coverage. [riff](sources.md#riff) | — |
| <a id="wave-rifx"></a>`wave-rifx` | WAVE — RIFX big-endian | .wav | R □ · W □ | B | [riff](sources.md#riff) | — |
| <a id="wave-rf64"></a>`wave-rf64` | RF64 / BW64 — Large WAVE files | .wav .rf64 | R □ · W □ | A | Handle ds64 sizes and long-duration streaming output. [bwf](sources.md#bwf) | — |
| <a id="wave-bwf"></a>`wave-bwf` | Broadcast WAVE — BWF metadata and timeline | .wav .bwf | R □ · W □ | B | [bwf](sources.md#bwf) | — |
| <a id="wave-compressed"></a>`wave-compressed` | WAVE — Compressed format-tag mappings | .wav | R □ · W □ | B | Container support is separate from ADPCM and other codecs. [riff](sources.md#riff) | — |
| <a id="wave64"></a>`wave64` | Wave64 — 64-bit chunk format | .w64 | R □ · W □ | B | [discovery](sources.md#discovery) | — |
| <a id="aiff"></a>`aiff` | AIFF — Big-endian integer PCM | .aif .aiff | R ◐ · W □ | B | Current sequential reader is mono/stereo. [aiff](sources.md#aiff) | — |
| <a id="aifc"></a>`aifc` | AIFF-C — Compressed / alternate PCM mappings | .aifc .aiff | R ◐ · W □ | B | Current mappings: NONE/twos, supported sowt and float32/64; no general compressed AIFF-C decoder. [aiff](sources.md#aiff) | — |
| <a id="caf"></a>`caf` | Core Audio Format — Chunked audio container | .caf | R □ · W □ | B | [caf](sources.md#caf) | — |
| <a id="au"></a>`au` | Sun / NeXT AU — Audio container | .au .snd | R □ · W □ | B | [discovery](sources.md#discovery) | — |
| <a id="flac-native"></a>`flac-native` | FLAC — Native file framing and metadata | .flac | R ◐ · W ◐ | A | Reads native framing and metadata. Writes one FLAC stream with a speaker mask and final sample and frame-size totals on seekable output. [flac](sources.md#flac) | [Audio codec and processing performance (28)](../performance/audio.md#flac-track) |
| <a id="flac-id3v2"></a>`flac-id3v2` | FLAC — Native framing with ID3 tags | .flac | R ◐ · D ◐ | B | Reads native FLAC after ID3v2.3 or ID3v2.4, including supported text and pictures and an optional ID3v1 trailer. [flac](sources.md#flac), [metadata](sources.md#metadata) | [flac-decode-id3v2](../performance/containers.md#flac-decode-id3v2) |
| <a id="mp3-file"></a>`mp3-file` | MP3 — Layer III frame stream with metadata | .mp3 | R ◐ · W □ | A | Writer means framing/metadata and stream copy, not MP3 compression. [mpeg-audio](sources.md#mpeg-audio), [metadata](sources.md#metadata) | [mp3-long](../performance/audio.md#mp3-long) |

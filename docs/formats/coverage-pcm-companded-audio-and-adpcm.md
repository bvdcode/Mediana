# PCM, companded audio and ADPCM

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#pcm-companded-audio-and-adpcm)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="pcm-u8"></a>`pcm-u8` | PCM — Unsigned 8-bit | — | D ◐ · E ◐ | A | Current PCM reading/conversion and WAVE output paths; not a general audio encoder factory. [riff](sources.md#riff) | — |
| <a id="pcm-s16"></a>`pcm-s16` | PCM — Signed 16-bit, LE/BE | — | D ◐ · E ◐ | A | Both byte orders and native frame conversion need explicit fixtures. [riff](sources.md#riff), [aiff](sources.md#aiff) | [Audio codec and processing performance (5)](../performance/audio.md#audio-resample) |
| <a id="pcm-s24"></a>`pcm-s24` | PCM — Packed signed 24-bit, LE/BE | — | D ◐ · E □ | A | Current decoding accepts supported 24-bit input; WAVE writer has no packed-24 output. [riff](sources.md#riff), [aiff](sources.md#aiff) | — |
| <a id="pcm-s32"></a>`pcm-s32` | PCM — Signed 32-bit, LE/BE | — | D ◐ · E ◐ | A | [riff](sources.md#riff), [aiff](sources.md#aiff) | — |
| <a id="pcm-validbits"></a>`pcm-validbits` | PCM — Valid bits within aligned storage | — | D ◐ · E □ | B | Includes non-byte-aligned precision and extensible WAVE valid-bit declarations. [riff](sources.md#riff), [aiff](sources.md#aiff) | — |
| <a id="pcm-f32"></a>`pcm-f32` | PCM — IEEE float32, LE/BE | — | D ◐ · E ◐ | A | [riff](sources.md#riff), [aiff](sources.md#aiff) | — |
| <a id="pcm-f64"></a>`pcm-f64` | PCM — IEEE float64, LE/BE | — | D ◐ · E ◐ | B | [riff](sources.md#riff), [aiff](sources.md#aiff) | — |
| <a id="g711-alaw"></a>`g711-alaw` | G.711 — A-law | .wav .avi .mov .aifc | D ◐ · E ◐ | B | PCM16 and RTP payloads with interleaved channels. [API](../audio-guide.md). [itu-audio](sources.md#itu-audio) | — |
| <a id="g711-mulaw"></a>`g711-mulaw` | G.711 — Mu-law | .wav .avi .mov .aifc | D ◐ · E ◐ | B | PCM16 and RTP payloads with interleaved channels. [API](../audio-guide.md). [itu-audio](sources.md#itu-audio) | — |
| <a id="adpcm-ima-wave"></a>`adpcm-ima-wave` | IMA ADPCM — WAVE block layout | .wav .avi | D ◐ · E □ | B | WAVE and block-aligned AVI input. [riff](sources.md#riff), [discovery](sources.md#discovery) | — |
| <a id="adpcm-ima-qt"></a>`adpcm-ima-qt` | IMA ADPCM — QuickTime block layout | — | D ◐ · E □ | B | [quicktime](sources.md#quicktime), [discovery](sources.md#discovery) | — |
| <a id="adpcm-ms"></a>`adpcm-ms` | Microsoft ADPCM — WAVE block layout | .wav .avi | D ◐ · E □ | B | WAVE and block-aligned AVI input. [riff](sources.md#riff), [discovery](sources.md#discovery) | — |
| <a id="adpcm-g726"></a>`adpcm-g726` | G.726 — ADPCM bit-rate modes | .wav | D ◐ · E ◐ | B | 16/24/32/40 kbps mono payload encode/decode with both packing orders and RIFF/WAVE decoding. [itu-audio](sources.md#itu-audio) | — |
| <a id="g722"></a>`g722` | G.722 — Wideband sub-band coding | .wav | D ◐ · E ◐ | B | 48/56/64 kbps payload encode/decode; 64 kbps mono RIFF/WAVE input and 8 kHz RTP clock. [itu-audio](sources.md#itu-audio) | — |

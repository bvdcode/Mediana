# Audio coding and sample representations

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#audio-coding-and-sample-representations)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="pcm-u8"></a>`pcm-u8` | PCM — Unsigned 8-bit | — | D ◐ · E ◐ | A | Current PCM reading/conversion and WAVE output paths; not a general audio encoder factory. [riff](sources.md#riff) | — |
| <a id="pcm-s16"></a>`pcm-s16` | PCM — Signed 16-bit, LE/BE | — | D ◐ · E ◐ | A | Both byte orders and native frame conversion need explicit fixtures. [riff](sources.md#riff), [aiff](sources.md#aiff) | [audio-resample](../performance/audio.md#audio-resample) |
| <a id="pcm-s24"></a>`pcm-s24` | PCM — Packed signed 24-bit, LE/BE | — | D ◐ · E □ | A | Current decoding accepts supported 24-bit input; WAVE writer has no packed-24 output. [riff](sources.md#riff), [aiff](sources.md#aiff) | — |
| <a id="pcm-s32"></a>`pcm-s32` | PCM — Signed 32-bit, LE/BE | — | D ◐ · E ◐ | A | [riff](sources.md#riff), [aiff](sources.md#aiff) | — |
| <a id="pcm-validbits"></a>`pcm-validbits` | PCM — Valid bits within aligned storage | — | D ◐ · E □ | B | Includes non-byte-aligned precision and extensible WAVE valid-bit declarations. [riff](sources.md#riff), [aiff](sources.md#aiff) | — |
| <a id="pcm-f32"></a>`pcm-f32` | PCM — IEEE float32, LE/BE | — | D ◐ · E ◐ | A | [riff](sources.md#riff), [aiff](sources.md#aiff) | — |
| <a id="pcm-f64"></a>`pcm-f64` | PCM — IEEE float64, LE/BE | — | D ◐ · E ◐ | B | [riff](sources.md#riff), [aiff](sources.md#aiff) | — |
| <a id="g711-alaw"></a>`g711-alaw` | G.711 — A-law | — | D ◐ · E □ | B | [itu-audio](sources.md#itu-audio) | — |
| <a id="g711-mulaw"></a>`g711-mulaw` | G.711 — Mu-law | — | D ◐ · E □ | B | [itu-audio](sources.md#itu-audio) | — |
| <a id="adpcm-ima-wave"></a>`adpcm-ima-wave` | IMA ADPCM — WAVE block layout | — | D ◐ · E □ | B | [riff](sources.md#riff), [discovery](sources.md#discovery) | — |
| <a id="adpcm-ima-qt"></a>`adpcm-ima-qt` | IMA ADPCM — QuickTime block layout | — | D ◐ · E □ | B | [quicktime](sources.md#quicktime), [discovery](sources.md#discovery) | — |
| <a id="adpcm-ms"></a>`adpcm-ms` | Microsoft ADPCM — WAVE block layout | — | D ◐ · E □ | B | [riff](sources.md#riff), [discovery](sources.md#discovery) | — |
| <a id="adpcm-g726"></a>`adpcm-g726` | G.726 — ADPCM bit-rate modes | — | D □ · E □ | C | [itu-audio](sources.md#itu-audio) | — |
| <a id="g722"></a>`g722` | G.722 — Wideband sub-band coding | — | D □ · E □ | C | [itu-audio](sources.md#itu-audio) | — |
| <a id="mp1"></a>`mp1` | MPEG Audio — MPEG-1/2 Layer I | .mp1 | D □ · E □ | B | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="mp2"></a>`mp2` | MPEG Audio — MPEG-1/2 Layer II | .mp2 | D □ · E □ | B | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="mp3-mpeg1"></a>`mp3-mpeg1` | MP3 — MPEG-1 Layer III | .mp3 | D ◐ · E □ | A | Decoder covers mono/stereo/joint stereo; managed mono/stereo Layer III encoding and MP3 file output. [mpeg-audio](sources.md#mpeg-audio) | [mp3-long](../performance/audio.md#mp3-long), [audio-resample](../performance/audio.md#audio-resample) |
| <a id="mp3-mpeg2"></a>`mp3-mpeg2` | MP3 — MPEG-2 Layer III lower sampling rates | .mp3 | D ◐ · E □ | A | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="mp3-mpeg25"></a>`mp3-mpeg25` | MP3 — MPEG-2.5 Layer III extension | .mp3 | D ◐ · E □ | B | Widely used non-ISO extension; track it separately from MPEG-2. [mpeg-audio](sources.md#mpeg-audio), [discovery](sources.md#discovery) | — |
| <a id="aac-lc"></a>`aac-lc` | AAC — Low Complexity, 1024/960-sample modes | — | D ◐ · E ◐ | A | Decodes 1024-sample AAC-LC with channel configurations 1–7 and encodes 1024-sample mono/stereo AAC-LC. [mpeg-audio](sources.md#mpeg-audio) | [aac-multichannel](../performance/audio.md#aac-multichannel) |
| <a id="aac-main"></a>`aac-main` | AAC — Main object type | — | D □ · E □ | C | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-ssr"></a>`aac-ssr` | AAC — Scalable Sample Rate | — | D □ · E □ | C | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-ltp"></a>`aac-ltp` | AAC — Long Term Prediction | — | D □ · E □ | C | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="heaac-v1"></a>`heaac-v1` | HE-AAC — AAC-LC plus SBR | — | D □ · E □ | A | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="heaac-v2"></a>`heaac-v2` | HE-AAC v2 — SBR plus Parametric Stereo | — | D □ · E □ | A | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-ld"></a>`aac-ld` | AAC-LD — Low Delay | — | D □ · E □ | B | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="aac-eld"></a>`aac-eld` | AAC-ELD — Enhanced Low Delay | — | D □ · E □ | B | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="usac"></a>`usac` | USAC / xHE-AAC — Unified speech and audio coding | — | D □ · E □ | B | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="mpeg-surround"></a>`mpeg-surround` | MPEG Surround — Spatial audio coding extension | — | D □ · E □ | C | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="mpegh-audio"></a>`mpegh-audio` | MPEG-H 3D Audio — Channel/object/scene-based audio | — | D □ · E □ | C | [mpeg-audio](sources.md#mpeg-audio) | — |
| <a id="flac-codec"></a>`flac-codec` | FLAC — Lossless sample coding | .flac | D ◐ · E □ | A | Current decoder has fixed/LPC prediction, Rice residuals, stereo decorrelation and CRC checks. [flac](sources.md#flac) | [flac-track](../performance/audio.md#flac-track), [flac-sustained](../performance/audio.md#flac-sustained) |
| <a id="alac"></a>`alac` | Apple Lossless — ALAC sample coding | — | D ◐ · E □ | A | [alac](sources.md#alac) | [alac-decode-m4a](../performance/audio.md#alac-decode-m4a), [alac-encode-m4a](../performance/audio.md#alac-encode-m4a) |
| <a id="opus-silk"></a>`opus-silk` | Opus — SILK speech mode | — | D ◐ · E □ | A | Public managed decoder covers SILK speech, DTX and mode transitions with independent PCM references; explicit loss/FEC APIs remain separate. [opus](sources.md#opus) | [opus-decode-silk-ogg](../performance/audio.md#opus-decode-silk-ogg), [opus-encode-ogg](../performance/audio.md#opus-encode-ogg) |
| <a id="opus-celt"></a>`opus-celt` | Opus — CELT transform mode | — | D ◐ · E □ | A | Public managed 48 kHz Float32 decoding covers CELT, transitions and retained-state recovery with independent libopus references. [opus](sources.md#opus) | [opus-decode-ogg](../performance/audio.md#opus-decode-ogg) |
| <a id="opus-hybrid"></a>`opus-hybrid` | Opus — Hybrid and mode transitions | — | D ◐ · E □ | A | Public managed decoder reconstructs hybrid frames and mode transitions, including redundancy and missing transition intervals; independent references cover the implemented scope. [opus](sources.md#opus) | [opus-decode-hybrid-ogg](../performance/audio.md#opus-decode-hybrid-ogg), [opus-encode-hybrid-ogg](../performance/audio.md#opus-encode-hybrid-ogg) |
| <a id="opus-multistream"></a>`opus-multistream` | Opus — Multistream and channel mappings | — | D ◐ · E □ | B | Public decoder supports channel mapping families 0, 1 and 255, including duplicate/silent channels; other families and ambisonics remain separate. [opus](sources.md#opus) | — |
| <a id="vorbis"></a>`vorbis` | Vorbis — Vorbis I mono/stereo/multichannel | — | D ◐ · E □ | A | [vorbis](sources.md#vorbis) | [vorbis-decode-ogg](../performance/audio.md#vorbis-decode-ogg), [vorbis-decode-stereo-ogg](../performance/audio.md#vorbis-decode-stereo-ogg), [vorbis-encode-ogg](../performance/audio.md#vorbis-encode-ogg) |
| <a id="speex-nb"></a>`speex-nb` | Speex — Narrowband | — | D □ · E □ | B | [speex](sources.md#speex) | — |
| <a id="speex-wb"></a>`speex-wb` | Speex — Wideband / ultra-wideband | — | D □ · E □ | B | [speex](sources.md#speex) | — |
| <a id="wavpack-lossless"></a>`wavpack-lossless` | WavPack — Lossless coding | .wv | D □ · E □ | B | [wavpack](sources.md#wavpack) | — |
| <a id="wavpack-hybrid"></a>`wavpack-hybrid` | WavPack — Hybrid lossy/correction streams | .wv .wvc | D □ · E □ | B | [wavpack](sources.md#wavpack) | — |
| <a id="ape"></a>`ape` | Monkey's Audio — APE revisions and compression modes | .ape | D □ · E □ | B | [discovery](sources.md#discovery) | — |
| <a id="tak"></a>`tak` | TAK — Lossless coding | .tak | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="tta"></a>`tta` | True Audio — Lossless coding | .tta | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="shorten"></a>`shorten` | Shorten — Lossless coding | .shn | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="mlp"></a>`mlp` | MLP — Lossless multichannel coding | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="truehd"></a>`truehd` | Dolby TrueHD — MLP-derived HD coding | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="ac3"></a>`ac3` | AC-3 — Dolby Digital | — | D ◐ · E □ | B | Float32 PCM decoding for the base channel modes and optional LFE at 32/44.1/48 kHz. [API](../../src/Mediana.Codecs.Ac3/README.md). [etsi-audio](sources.md#etsi-audio) | [ac3-decode-track](../performance/audio.md#ac3-decode-track), [ac3-decode-fate-quad](../performance/audio.md#ac3-decode-fate-quad), [ac3-decode-samples-51](../performance/audio.md#ac3-decode-samples-51), [ac3-encode-track](../performance/audio.md#ac3-encode-track) |
| <a id="eac3"></a>`eac3` | E-AC-3 — Dolby Digital Plus | — | D ◐ · E □ | B | Single programme with an AC-3 or E-AC-3 main and dependent channels. Output uses up to 16 channels of Float32 PCM. [API](../../src/Mediana.Codecs.Ac3/README.md). [etsi-audio](sources.md#etsi-audio) | [eac3-decode-track](../performance/audio.md#eac3-decode-track), [eac3-decode-fate-spx-stereo](../performance/audio.md#eac3-decode-fate-spx-stereo), [eac3-decode-fate-spx-51](../performance/audio.md#eac3-decode-fate-spx-51), [eac3-decode-fate-mixed-71](../performance/audio.md#eac3-decode-fate-mixed-71), [eac3-decode-samples-51](../performance/audio.md#eac3-decode-samples-51), [eac3-encode-track](../performance/audio.md#eac3-encode-track) |
| <a id="dts-core"></a>`dts-core` | DTS — Core coding | — | D ◐ · E □ | B | [discovery](sources.md#discovery) | [dts-decode-mkv](../performance/audio.md#dts-decode-mkv), [dts-encode-track](../performance/audio.md#dts-encode-track) |
| <a id="dts-hd"></a>`dts-hd` | DTS-HD — High-resolution / lossless extensions | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="amr-nb"></a>`amr-nb` | AMR — Narrowband | .amr | D □ · E □ | B | [etsi-audio](sources.md#etsi-audio) | — |
| <a id="amr-wb"></a>`amr-wb` | AMR-WB — Wideband | .awb | D □ · E □ | B | [etsi-audio](sources.md#etsi-audio) | — |
| <a id="gsm"></a>`gsm` | GSM Full Rate — Speech frames | .gsm | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="ilbc"></a>`ilbc` | iLBC — Internet low-bit-rate speech | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="g729"></a>`g729` | G.729 — CS-ACELP speech | — | D □ · E □ | C | [itu-audio](sources.md#itu-audio) | — |
| <a id="wma"></a>`wma` | Windows Media Audio — Standard coding revisions | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="wma-pro"></a>`wma-pro` | Windows Media Audio — Professional coding | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="wma-lossless"></a>`wma-lossless` | Windows Media Audio — Lossless coding | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="dsd"></a>`dsd` | DSD — One-bit samples and channel layout | .dsf .dff | D □ · E □ | C | DSF/DFF wrappers and DSD-to-PCM processing require separate coverage. [discovery](sources.md#discovery) | — |
| <a id="dst"></a>`dst` | DST — Lossless DSD coding | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="midi-smf"></a>`midi-smf` | Standard MIDI File — Type 0/1/2 event sequences | .mid .midi | R □ · V □ · W □ | B | Playback requires an explicit synthesis/instrument-bank contract, not an audio decoder label. [discovery](sources.md#discovery) | — |
| <a id="tracker-mod"></a>`tracker-mod` | Tracker modules — MOD/XM/S3M/IT families | .mod .xm .s3m .it | R □ · V □ · W □ | C | Split formats before implementation; rendering includes sample mixing and effect semantics. [discovery](sources.md#discovery) | — |

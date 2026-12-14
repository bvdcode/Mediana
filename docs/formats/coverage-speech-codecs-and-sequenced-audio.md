# Speech codecs and sequenced audio

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#speech-codecs-and-sequenced-audio)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="speex-nb"></a>`speex-nb` | Speex — Narrowband | — | D □ · E □ | B | [speex](sources.md#speex) | — |
| <a id="speex-wb"></a>`speex-wb` | Speex — Wideband / ultra-wideband | — | D □ · E □ | B | [speex](sources.md#speex) | — |
| <a id="amr-nb"></a>`amr-nb` | AMR — Narrowband | .amr | D □ · E □ | B | [etsi-audio](sources.md#etsi-audio) | — |
| <a id="amr-wb"></a>`amr-wb` | AMR-WB — Wideband | .awb | D □ · E □ | B | [etsi-audio](sources.md#etsi-audio) | — |
| <a id="gsm"></a>`gsm` | GSM Full Rate — Speech frames | .gsm | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="ilbc"></a>`ilbc` | iLBC — Internet low-bit-rate speech | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="g729"></a>`g729` | G.729 — 8 kbps CS-ACELP speech | .bit | D ◐ · E ◐ | B | Packed G.729 speech encoding and decoding, G.192 BIT reading and writing, and speech frame erasure concealment. [itu-audio](sources.md#itu-audio) | — |
| <a id="midi-smf"></a>`midi-smf` | Standard MIDI File — Type 0/1/2 event sequences | .mid .midi | R □ · V □ · W □ | B | Playback requires an explicit synthesis/instrument-bank contract, not an audio decoder label. [discovery](sources.md#discovery) | — |
| <a id="tracker-mod"></a>`tracker-mod` | Tracker modules — MOD/XM/S3M/IT families | .mod .xm .s3m .it | R □ · V □ · W □ | C | Split formats before implementation; rendering includes sample mixing and effect semantics. [discovery](sources.md#discovery) | — |

# Lossless and direct-stream audio

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#lossless-and-direct-stream-audio)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="flac-codec"></a>`flac-codec` | FLAC — Lossless sample coding | .flac | D ◐ · E ◐ | A | Decodes fixed and linear predictors. Encodes signed PCM with fixed and optional linear prediction, Rice residuals, stereo assignments and frame CRC. [flac](sources.md#flac) | [Audio codec and processing performance (36)](../performance/audio.md#flac-track) |
| <a id="alac"></a>`alac` | Apple Lossless — ALAC sample coding | — | D ◐ · E ◐ | A | Managed decoding and mono/stereo signed16 and signed32 encoding. [API](../alac.md). [alac](sources.md#alac) | [Audio codec and processing performance (3)](../performance/audio.md#alac-decode-m4a) |
| <a id="wavpack-lossless"></a>`wavpack-lossless` | WavPack — Lossless coding | .wv | D □ · E □ | B | [wavpack](sources.md#wavpack) | — |
| <a id="wavpack-hybrid"></a>`wavpack-hybrid` | WavPack — Hybrid lossy/correction streams | .wv .wvc | D □ · E □ | B | [wavpack](sources.md#wavpack) | — |
| <a id="ape"></a>`ape` | Monkey's Audio — APE revisions and compression modes | .ape | D □ · E □ | B | [discovery](sources.md#discovery) | — |
| <a id="tak"></a>`tak` | TAK — Lossless coding | .tak | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="tta"></a>`tta` | True Audio — Lossless coding | .tta | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="shorten"></a>`shorten` | Shorten — Lossless coding | .shn | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="mlp"></a>`mlp` | MLP — Lossless multichannel coding | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="truehd"></a>`truehd` | Dolby TrueHD — MLP-derived HD coding | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="wma-lossless"></a>`wma-lossless` | Windows Media Audio — Lossless coding | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |
| <a id="dsd"></a>`dsd` | DSD — One-bit samples and channel layout | .dsf .dff | D □ · E □ | C | DSF/DFF wrappers and DSD-to-PCM processing require separate coverage. [discovery](sources.md#discovery) | — |
| <a id="dst"></a>`dst` | DST — Lossless DSD coding | — | D □ · E □ | C | [discovery](sources.md#discovery) | — |

# JPEG families and monochrome coding

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#jpeg-families-and-monochrome-coding)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="jpeg-baseline"></a>`jpeg-baseline` | JPEG — Baseline sequential Huffman DCT, 8-bit | .jpg .jpeg .jpe | D ◐ · E ◐ | A | Grayscale/three-component decoding and streamed baseline encoding with quality and 4:4:4/4:2:2/4:2:0 sampling. [jpeg](sources.md#jpeg) | [jpeg-photo](../performance/images.md#jpeg-photo), [pdf-scan](../performance/images.md#pdf-scan) |
| <a id="jpeg-sequential"></a>`jpeg-sequential` | JPEG — Extended sequential Huffman DCT, 8/12-bit | .jpg .jpeg | D ◐ · E □ | B | Current SOF1 decoder is 8-bit; 12-bit precision remains open. [jpeg](sources.md#jpeg) | — |
| <a id="jpeg-progressive"></a>`jpeg-progressive` | JPEG — Progressive Huffman DCT, 8/12-bit | .jpg .jpeg | D ◐ · E □ | A | Current SOF2 decoder is 8-bit; no encoder or 12-bit reconstruction yet. [jpeg](sources.md#jpeg) | [jpeg-photo-progressive](../performance/images.md#jpeg-photo-progressive) |
| <a id="jpeg-arithmetic"></a>`jpeg-arithmetic` | JPEG — Arithmetic DCT coding | .jpg .jpeg | D □ · E □ | B | [jpeg](sources.md#jpeg) | — |
| <a id="jpeg-lossless"></a>`jpeg-lossless` | JPEG — Predictive lossless, Huffman/arithmetic | .jpg .jpeg | D ◐ · E □ | B | Original JPEG lossless is distinct from JPEG-LS and JPEG XL. [jpeg](sources.md#jpeg) | — |
| <a id="jpeg-hierarchical"></a>`jpeg-hierarchical` | JPEG — Hierarchical modes | .jpg .jpeg | D □ · E □ | C | [jpeg](sources.md#jpeg) | — |
| <a id="jpeg-cmyk"></a>`jpeg-cmyk` | JPEG — Four-component CMYK / YCCK presentation | .jpg .jpeg | D ◐ · E □ | A | Device CMYK, Adobe inverted CMYK and YCCK; embedded CMYK ICC v2/v4 AToB LUT conversion to sRGB with independent pixel references. [jpeg](sources.md#jpeg), [metadata](sources.md#metadata) | — |
| <a id="jpeg-mpo"></a>`jpeg-mpo` | MPO — Multi-picture JPEG | .mpo | D □ · E □ | B | [jpeg](sources.md#jpeg), [metadata](sources.md#metadata), [discovery](sources.md#discovery) | — |
| <a id="jpegls-lossless"></a>`jpegls-lossless` | JPEG-LS — Part 1 lossless | .jls | D □ · E □ | B | [jpegls](sources.md#jpegls) | — |
| <a id="jpegls-near"></a>`jpegls-near` | JPEG-LS — Part 1 near-lossless | .jls | D □ · E □ | B | [jpegls](sources.md#jpegls) | — |
| <a id="jpegls-extensions"></a>`jpegls-extensions` | JPEG-LS — Part 2 extensions | .jls | D □ · E □ | C | [jpegls](sources.md#jpegls) | — |
| <a id="j2k-reversible"></a>`j2k-reversible` | JPEG 2000 — Part 1 reversible 5/3 | .j2k .j2c .jpc | D ◐ · E □ | A | Current decoder covers integer components; packet/header extensions remain open. [jpeg2000](sources.md#jpeg2000) | [jp2-scan](../performance/images.md#jp2-scan) |
| <a id="j2k-irreversible"></a>`j2k-irreversible` | JPEG 2000 — Part 1 irreversible 9/7 | .j2k .j2c .jpc | D ◐ · E □ | A | Current tests include independent references with an explicit numeric tolerance. [jpeg2000](sources.md#jpeg2000) | — |
| <a id="j2k-part2"></a>`j2k-part2` | JPEG 2000 — Part 2 coding extensions | .j2k .jpx | D □ · E □ | B | [jpeg2000](sources.md#jpeg2000) | — |
| <a id="htj2k"></a>`htj2k` | HTJ2K — JPEG 2000 Part 15 block coding | .j2k .jhc .jph | D □ · E □ | B | Track HT block coding independently of JP2/JPX wrappers. [htj2k](sources.md#htj2k) | — |
| <a id="jpegxr"></a>`jpegxr` | JPEG XR — HD Photo coding | .jxr .wdp .hdp | D □ · E □ | B | [jpegxr](sources.md#jpegxr) | — |
| <a id="jpegxs"></a>`jpegxs` | JPEG XS — Low-latency coding profiles | .jxs | D □ · E □ | C | Split profiles when a concrete use case and conformance corpus are selected. [jpegxs](sources.md#jpegxs) | — |
| <a id="jbig1"></a>`jbig1` | JBIG — T.82 bi-level coding | .jbg .jbig | D □ · E □ | B | [jbig](sources.md#jbig) | — |
| <a id="jbig2-sequential"></a>`jbig2-sequential` | JBIG2 — Sequential standalone pages | .jb2 .jbig2 | D ◐ · E □ | A | Current decoder has bounded arithmetic/Huffman/MMR regions and dictionaries. [jbig](sources.md#jbig) | [jbig2-scan](../performance/images.md#jbig2-scan) |
| <a id="jbig2-random"></a>`jbig2-random` | JBIG2 — Random-access organization | .jb2 .jbig2 | D ◐ · E □ | B | [jbig](sources.md#jbig) | — |
| <a id="jbig2-embedded"></a>`jbig2-embedded` | JBIG2 — Embedded streams with globals | — | D ◐ · E □ | A | Used for PDF images; not a standalone-file wrapper. [jbig](sources.md#jbig), [pdf](sources.md#pdf) | — |
| <a id="fax-t4"></a>`fax-t4` | CCITT Group 3 — T.4 one-/two-dimensional fax coding | — | D □ · E □ | B | [jbig](sources.md#jbig) | — |
| <a id="fax-t6"></a>`fax-t6` | CCITT Group 4 — T.6 MMR coding | — | D □ · E □ | B | An internal JBIG2 primitive is not yet a general exposed image decoder. [jbig](sources.md#jbig) | — |

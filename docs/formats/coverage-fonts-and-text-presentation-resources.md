# Fonts and text presentation resources

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#fonts-and-text-presentation-resources)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="font-truetype"></a>`font-truetype` | TrueType / OpenType — glyf outlines and metrics | .ttf .otf | R ◐ · W □ | A | Current outline/font-name subset is shared by drawing and document modules. [opentype](sources.md#opentype) | — |
| <a id="font-cff1"></a>`font-cff1` | OpenType — CFF1 Type 2 outlines | .otf | R ◐ · W □ | A | Current name-keyed subset; CID-keyed coverage remains open. [opentype](sources.md#opentype) | — |
| <a id="font-cff-cid"></a>`font-cff-cid` | OpenType / CFF — CID-keyed CFF1 fonts | .otf | R □ · W □ | B | [opentype](sources.md#opentype) | — |
| <a id="font-cff2"></a>`font-cff2` | OpenType — CFF2 outlines | .otf | R □ · W □ | B | [opentype](sources.md#opentype) | — |
| <a id="font-collection"></a>`font-collection` | TrueType Collection — TTC / OTC multiple faces | .ttc .otc | R ◐ · W □ | B | Read: TrueTypeFont opens the first TTC face. Face enumeration, selection and broader TTC/OTC coverage remain open. [opentype](sources.md#opentype) | — |
| <a id="font-variable"></a>`font-variable` | OpenType — Variable axes and outline/metric variation | .ttf .otf | R □ · W □ | B | [opentype](sources.md#opentype) | — |
| <a id="font-colr"></a>`font-colr` | OpenType — COLR/CPAL color glyphs v0/v1 | .ttf .otf | R □ · W □ | B | [opentype](sources.md#opentype) | — |
| <a id="font-bitmap"></a>`font-bitmap` | OpenType — CBDT/CBLC, EBDT/EBLC and sbix glyphs | .ttf .otf | R □ · W □ | B | [opentype](sources.md#opentype) | — |
| <a id="font-svg"></a>`font-svg` | OpenType — SVG glyph documents | .ttf .otf | R □ · W □ | B | [opentype](sources.md#opentype), [svg](sources.md#svg) | — |
| <a id="font-woff"></a>`font-woff` | WOFF — Web font wrapper | .woff | R ◐ · W □ | B | Read: WOFF 1 table reconstruction, including raw and zlib-compressed tables, through TrueTypeFont. Wrapper conformance fixtures and writing remain open. [opentype](sources.md#opentype) | — |
| <a id="font-woff2"></a>`font-woff2` | WOFF2 — Transformed/compressed web font wrapper | .woff2 | R □ · W □ | B | [opentype](sources.md#opentype) | — |
| <a id="font-type1"></a>`font-type1` | PostScript Type 1 — PFA / PFB font programs | .pfa .pfb | R □ · W □ | B | [pdf](sources.md#pdf), [discovery](sources.md#discovery) | — |
| <a id="font-type3"></a>`font-type3` | PDF Type 3 — Embedded glyph content streams | — | R ◐ | A | Current PDF subset draws glyph streams through the page renderer. [pdf](sources.md#pdf) | — |
| <a id="font-shaping"></a>`font-shaping` | OpenType layout — GSUB/GPOS and script shaping | — | R ◐ · V ◐ | A | Read/render: GPOS kern pair positioning and legacy kern pairs, applied by SVG text. GSUB, script shaping and bidi remain open. [opentype](sources.md#opentype) | — |

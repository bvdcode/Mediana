# Vector graphics and 2D animation

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#vector-graphics-and-2d-animation)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="svg-static"></a>`svg-static` | SVG — Static SVG 1.1/2 scene subset | .svg | R ◐ · V ◐ · W □ | A | Current rasterizer covers paths, styles, text, masks, filters and embedded PNG; authoring/export is open. [svg](sources.md#svg) | [svg-scene](../performance/images.md#svg-scene) |
| <a id="svg-compressed"></a>`svg-compressed` | SVGZ — Gzip-compressed SVG | .svgz | R □ · V □ · W □ | B | [svg](sources.md#svg) | — |
| <a id="svg-animation"></a>`svg-animation` | SVG — Declarative/CSS animation | .svg | R □ · V □ · W □ | B | Timeline evaluation is separate from static rendering. [svg](sources.md#svg), [html](sources.md#html) | — |
| <a id="lottie-json"></a>`lottie-json` | Lottie — JSON 2D animation | .json .lottie.json | R ◐ · V ◐ · W □ | A | Current renderer uses a bounded 2D subset; no document writer. [lottie](sources.md#lottie) | [tgs-animation](../performance/images.md#tgs-animation) |
| <a id="tgs"></a>`tgs` | TGS — Gzip Lottie sticker animation | .tgs | R ◐ · V ◐ · W □ | A | CLI can use stored expression values and omit Puppet with explicit warnings; these are not implemented effects. [lottie](sources.md#lottie) | [tgs-animation](../performance/images.md#tgs-animation) |
| <a id="dotlottie"></a>`dotlottie` | dotLottie — Packaged animations and resources | .lottie | R □ · V □ · W □ | B | [lottie](sources.md#lottie), [discovery](sources.md#discovery) | — |
| <a id="wmf"></a>`wmf` | Windows Metafile — 16-bit vector record stream | .wmf | R □ · V □ · W □ | B | [discovery](sources.md#discovery) | — |
| <a id="emf"></a>`emf` | Enhanced Metafile — EMF records | .emf | R ◐ · V ◐ · W □ | B | [discovery](sources.md#discovery) | — |
| <a id="emf-plus"></a>`emf-plus` | EMF+ — Extended GDI+ records | .emf | R □ · V □ · W □ | B | [discovery](sources.md#discovery) | — |
| <a id="postscript"></a>`postscript` | PostScript / EPS — Page description / encapsulated artwork | .ps .eps | R □ · V □ · W □ | C | Interpretation, fonts and execution/resource limits require a dedicated design. [discovery](sources.md#discovery) | — |
| <a id="swf"></a>`swf` | SWF — Timeline/vector media without application scripting | .swf | R □ · V □ · W □ | C | Define static/timeline scope separately from executable ActionScript content. [discovery](sources.md#discovery) | — |

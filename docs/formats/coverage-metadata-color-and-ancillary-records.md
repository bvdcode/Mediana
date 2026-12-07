# Metadata, color and ancillary records

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#metadata-color-and-ancillary-records)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="id3v2"></a>`id3v2` | ID3v2 — Text, artwork and structured frames | — | R ◐ · W □ | A | Current MP3 reader exposes supported text and original pictures, not every frame/revision. [metadata](sources.md#metadata) | — |
| <a id="id3v1"></a>`id3v1` | ID3v1 — Legacy fixed-length tags | — | R ◐ · W □ | B | Read: Latin-1 ID3v1/v1.1 trailer fields after packet EOF; retained separately from ID3v2. Writing remains open. [metadata](sources.md#metadata) | — |
| <a id="vorbis-comments"></a>`vorbis-comments` | Vorbis comments — Text metadata and picture mappings | — | R ◐ · W □ | A | Current native FLAC reader provides supported comments and pictures. [flac](sources.md#flac), [vorbis](sources.md#vorbis) | — |
| <a id="mp4-metadata"></a>`mp4-metadata` | MP4 / QuickTime metadata — iTunes, indexed keys and artwork | — | R ◐ · W □ | A | Current movie-level text and original cover extraction; broader namespaces remain open. [iso-bmff](sources.md#iso-bmff), [quicktime](sources.md#quicktime) | — |
| <a id="exif"></a>`exif` | Exif — TIFF directories and presentation tags | — | R ◐ · W □ | A | Current JPEG parser applies primary orientation and supported color/aspect declarations. [metadata](sources.md#metadata) | — |
| <a id="xmp"></a>`xmp` | XMP — Embedded and sidecar metadata | .xmp | R □ · W □ | B | [metadata](sources.md#metadata) | — |
| <a id="iptc"></a>`iptc` | IPTC — IIM / image metadata mappings | — | R □ · W □ | B | [metadata](sources.md#metadata), [discovery](sources.md#discovery) | — |
| <a id="icc"></a>`icc` | ICC — v2/v4 profiles and color transforms | .icc .icm | R □ · W □ | A | Detecting or retaining a profile is not a color-management implementation. [metadata](sources.md#metadata) | — |
| <a id="hdr-static"></a>`hdr-static` | HDR metadata — Mastering display and content light levels | — | R □ · W □ | B | [h265](sources.md#h265), [av1](sources.md#av1) | — |
| <a id="hdr-dynamic"></a>`hdr-dynamic` | HDR metadata — Dynamic metadata / gain maps | — | R □ · W □ | B | Split the selected metadata standards and mapping revisions before implementation. [h265](sources.md#h265), [avif](sources.md#avif), [jpegxl](sources.md#jpegxl), [metadata](sources.md#metadata) | — |
| <a id="spherical"></a>`spherical` | Spherical media — 360-degree / projection / stereo metadata | — | R □ · W □ | C | [iso-bmff](sources.md#iso-bmff), [discovery](sources.md#discovery) | — |
| <a id="timecode"></a>`timecode` | Timecode — Media timecode tracks and records | — | R □ · W □ | B | [quicktime](sources.md#quicktime), [mxf](sources.md#mxf) | — |

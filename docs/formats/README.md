# Format implementation catalog

Mediana's target formats and independently tracked operations.

**499 variants · 1127 operations · 28 groups.**

**Existing implementations: 232 variants · 310 operations.** These counts include implemented subsets.

[How to use the checklist and verify completion](guide.md) · [Specifications](sources.md) ·
[Format definitions (CSV)](catalog.csv) · [Operation checklist (CSV)](checks.csv) · [Representative performance comparisons](../performance/README.md) · [Render.NET coverage and remaining modules](../rendering-coverage.md)

R = read structure/demux; D = decode; V = render; E = encode; W = write/mux/export.
□ planned; ◐ implemented subset; ✓ complete for the stated scope. A = core; B = expansion;
C = specialist/legacy exploration. These tiers do not prescribe a fixed development order.

The tables show implementation only. Samples, correctness, CPU, memory and Native AOT
have separate cells **for each operation** in `checks.csv`. An implementation mark
does not close these checks. Existing subsets remain ◐ until the row's scope is covered.

Update the two CSV sources, then run `python3 tools/format-catalog.py` from the repository root.
Verify the tables with `python3 tools/format-catalog.py --check`.

| Group | Implemented variants | Target variants | Implemented operations | Target operations |
| --- | ---: | ---: | ---: | ---: |
| <a id="multimedia-containers"></a>[Multimedia containers](coverage-multimedia-containers.md) | 18 | 24 | 30 | 48 |
| <a id="audio-containers"></a>[Audio containers](coverage-audio-containers.md) | 7 | 14 | 11 | 28 |
| <a id="image-and-texture-containers"></a>[Image and texture containers](coverage-image-and-texture-containers.md) | 3 | 9 | 3 | 18 |
| <a id="elementary-streams-and-packet-representations"></a>[Elementary streams and packet representations](coverage-elementary-streams-and-packet-representations.md) | 13 | 18 | 17 | 36 |
| <a id="jpeg-families-and-monochrome-coding"></a>[JPEG families and monochrome coding](coverage-jpeg-families-and-monochrome-coding.md) | 10 | 23 | 11 | 46 |
| <a id="web-images-and-modern-still-image-coding"></a>[Web images and modern still-image coding](coverage-web-images-and-modern-still-image-coding.md) | 15 | 26 | 20 | 52 |
| <a id="raster-files-archives-and-camera-images"></a>[Raster files, archives and camera images](coverage-raster-files-archives-and-camera-images.md) | 28 | 36 | 32 | 74 |
| <a id="hdr-scientific-images-and-raw-sample-layouts"></a>[HDR, scientific images and raw sample layouts](coverage-hdr-scientific-images-and-raw-sample-layouts.md) | 2 | 16 | 3 | 33 |
| <a id="gpu-texture-coding"></a>[GPU texture coding](coverage-gpu-texture-coding.md) | 0 | 14 | 0 | 28 |
| <a id="avc-hevc-and-vvc-video"></a>[AVC, HEVC and VVC video](coverage-avc-hevc-and-vvc-video.md) | 29 | 38 | 32 | 75 |
| <a id="av1-av2-and-vpx-video"></a>[AV1, AV2 and VPx video](coverage-av1-av2-and-vpx-video.md) | 12 | 15 | 14 | 30 |
| <a id="mpeg-and-other-inter-frame-video"></a>[MPEG and other inter-frame video](coverage-mpeg-and-other-inter-frame-video.md) | 8 | 15 | 8 | 30 |
| <a id="intra-frame-lossless-and-raw-video"></a>[Intra-frame, lossless and raw video](coverage-intra-frame-lossless-and-raw-video.md) | 12 | 16 | 15 | 32 |
| <a id="pcm-companded-audio-and-adpcm"></a>[PCM, companded audio and ADPCM](coverage-pcm-companded-audio-and-adpcm.md) | 14 | 14 | 23 | 28 |
| <a id="mpeg-audio"></a>[MPEG audio](coverage-mpeg-audio.md) | 5 | 16 | 6 | 32 |
| <a id="lossless-and-direct-stream-audio"></a>[Lossless and direct-stream audio](coverage-lossless-and-direct-stream-audio.md) | 2 | 13 | 4 | 26 |
| <a id="perceptual-and-multichannel-audio"></a>[Perceptual and multichannel audio](coverage-perceptual-and-multichannel-audio.md) | 8 | 11 | 8 | 22 |
| <a id="speech-codecs-and-sequenced-audio"></a>[Speech codecs and sequenced audio](coverage-speech-codecs-and-sequenced-audio.md) | 1 | 9 | 2 | 20 |
| <a id="vector-graphics-and-2d-animation"></a>[Vector graphics and 2D animation](coverage-vector-graphics-and-2d-animation.md) | 4 | 11 | 8 | 33 |
| <a id="documents-spreadsheets-and-presentations"></a>[Documents, spreadsheets and presentations](coverage-documents-spreadsheets-and-presentations.md) | 16 | 40 | 27 | 118 |
| <a id="fonts-and-text-presentation-resources"></a>[Fonts and text presentation resources](coverage-fonts-and-text-presentation-resources.md) | 6 | 14 | 7 | 27 |
| <a id="subtitles-captions-and-timed-graphics"></a>[Subtitles, captions and timed graphics](coverage-subtitles-captions-and-timed-graphics.md) | 0 | 13 | 0 | 39 |
| <a id="streaming-presentations-and-transport-protocols"></a>[Streaming presentations and transport protocols](coverage-streaming-presentations-and-transport-protocols.md) | 5 | 13 | 6 | 26 |
| <a id="metadata-color-and-ancillary-records"></a>[Metadata, color and ancillary records](coverage-metadata-color-and-ancillary-records.md) | 5 | 12 | 5 | 24 |
| <a id="3d-meshes-and-manufacturing-interchange"></a>[3D meshes and manufacturing interchange](coverage-3d-meshes-and-manufacturing-interchange.md) | 5 | 14 | 10 | 41 |
| <a id="3d-scenes-materials-and-animation"></a>[3D scenes, materials and animation](coverage-3d-scenes-materials-and-animation.md) | 0 | 20 | 0 | 60 |
| <a id="cad-bim-and-engineering-geometry"></a>[CAD, BIM and engineering geometry](coverage-cad-bim-and-engineering-geometry.md) | 3 | 18 | 6 | 54 |
| <a id="point-clouds-geometry-compression-and-volumes"></a>[Point clouds, geometry compression and volumes](coverage-point-clouds-geometry-compression-and-volumes.md) | 1 | 17 | 2 | 47 |

# NuGet packages

[Documentation](README.md)

Library packages target .NET 11 and share a release version. Install `Mediana.Auto` for [automatic file operations](automatic-files.md). Install [Mediana](https://www.nuget.org/packages/Mediana/) for the media engine and add the format or processing modules you use. Standalone modules, such as image codecs, can also be used directly.

- [Core and execution](#core-and-execution)
- [Containers and streaming](#containers-and-streaming)
- [Audio codecs](#audio-codecs)
- [Video codecs](#video-codecs)
- [Documents and 3D](#documents-and-3d)
- [Images and drawing](#images-and-drawing)

## Core and execution

| Package | Purpose |
| --- | --- |
| `Mediana.Auto` | Stream-based file detection, previews, conversion and on-demand HLS with built-in modules |
| `Mediana` | Media engine and explicit registration of input and output modules ([API](library-guide.md)) |
| `Mediana.Codecs` | Separate input/output codec protocol and video/audio decoder/encoder factories |
| `Mediana.Containers` | Reader/writer factory contracts and explicit writer finalization |
| `Mediana.Core` | Rational time, stream metadata, packets, video/PCM frames, buffer ownership and allocation budgets |
| `Mediana.Execution` | Pull-driven decoding, shared A/V demux, encoding/remux operations, delayed output and cancellation |
| `Mediana.Formats` | Shared codec configuration syntax, elementary framing and access-unit conversion |
| `Mediana.IO` | Sequential and random access byte sources, stream ownership and probe replay |
| `Mediana.Processing` | SDR conversion to sRGB, preview geometry, PCM conversion, channel matrices, sinc resampling and pull-driven waveform RMS/peak |

## Containers and streaming

| Package | Purpose |
| --- | --- |
| `Mediana.Containers.Ac3` | Indexed raw AC-3/E-AC-3 frame sets, exact sample clocks and opening channel metadata |
| `Mediana.Containers.Adts` | Streaming/indexed ADTS transport reading, CRC, multiple AAC blocks and exact core sample clocks |
| `Mediana.Containers.Aiff` | Sequential AIFF and AIFF-C PCM, G.711 and Apple IMA4 reading |
| `Mediana.Containers.Asf` | ASF/WMV audio and video media objects with native header metadata |
| `Mediana.Containers.Avi` | Indexed RIFF/AVI and OpenDML DV25/FFV1/HuffYUV/Lagarith/MJPEG/MPEG-4 Visual/Ut Video/PCM/G.711/ADPCM input ([API](avi.md)) |
| `Mediana.Containers.Vc3` | Elementary DNxHD/DNxHR picture reader with optional caller-supplied timing ([API](vc3.md)) |
| `Mediana.Containers.Av1` | Forward-only AV1 Annex B and low-overhead OBU input ([API](av1-container-mapping.md#elementary-av1)) |
| `Mediana.Containers.Flac` | Native FLAC STREAMINFO, Vorbis comments, original pictures, compressed chunks and a single-stream writer |
| `Mediana.Containers.Matroska` | [Indexed MKV/MKA/WebM reading and packet mapping for AVC, HEVC, AV1, VP8/VP9, AAC, MP2, MP3, AC-3, Opus, Vorbis and FLAC](matroska-ebml.md) |
| `Mediana.Containers.Mp3` | MPEG Layer III frames, ID3 text and original pictures, Xing/Info and coded timing |
| `Mediana.Containers.Mp4` | MP4/MOV/M4A metadata and packet reading, original cover art, classic MP4 writing for AVC, HEVC, AV1, AAC and ALAC, and fragmented MP4 writing for AVC, HEVC, AV1 and AAC |
| `Mediana.Containers.MpegTs` | MPEG-TS, MPEG-PS and MPEG-2 elementary video input, plus a single-program AVC/AAC/MP3 transport-stream writer |
| `Mediana.Containers.Mxf` | [MXF OP1a and OP-Atom indexed picture and PCM reading, material timecode and D-10 audio](mxf.md) |
| `Mediana.Containers.Ogg` | Ogg Theora, Opus, Vorbis and FLAC packet reading, comments, granule clocks, indexed seek and streaming FLAC writing. [API](ogg-reading.md) |
| `Mediana.Containers.G729` | G.729 G.192 BIT reading and forward-only writing with exact sample timestamps |
| `Mediana.Containers.Wave` | Sequential RIFF/WAVE integer/float PCM, G.711 A-law and μ-law, G.722, IMA ADPCM and Microsoft ADPCM reading |
| `Mediana.Streaming.Hls` | MP4 stream-copy HLS, streaming AVC variants, continuous AAC/MP3 audio playlists and measured transport output |
| `Mediana.Streaming.Http` | [Motion JPEG over HTTP and multipart response streams](live-media.md) |
| `Mediana.Streaming.Rtp` | RTP packetization, media depacketization, reception statistics and RTCP reports |
| `Mediana.Streaming.Rtsp` | Live RTSP input over interleaved TCP or UDP with RTCP clock mapping and receiver reports |

## Audio codecs

| Package | Purpose |
| --- | --- |
| `Mediana.Codecs.Aac` | AAC-LC decoding through 7.1 wide, HE-AAC with SBR and parametric stereo, and mono/stereo AAC-LC encoding ([encoding](aac-encoding.md), [HE-AAC](he-aac-decoding.md)) |
| `Mediana.Codecs.Ac3` | Managed AC-3/E-AC-3 transforms, coupling, spectral extension, transient processing and dependent channels ([API](../src/Mediana.Codecs.Ac3/README.md)) |
| `Mediana.Codecs.Alac` | Managed Apple Lossless decoding and mono/stereo signed PCM encoding, M4A metadata and indexed seeking. [Details](alac.md) |
| `Mediana.Codecs.Dts` | Managed DTS Core decoding, MKV metadata and indexed seeking; [details](dts.md) |
| `Mediana.Codecs.Flac` | Managed lossless FLAC decoding and signed PCM encoding with fixed and optional linear prediction |
| `Mediana.Codecs.G722` | Managed mono G.722 payload encoding and decoding at 48/56/64 kbps, plus G.722 WAVE decoding |
| `Mediana.Codecs.G729` | Managed 8 kbps G.729 speech encoding and decoding, including Annex A and frame erasure concealment |
| `Mediana.Codecs.Mp3` | MPEG-1/2/2.5 Layer III to float32 PCM, all standard rates, mono/stereo and joint stereo |
| `Mediana.Codecs.Opus` | Managed SILK/CELT/hybrid PCM, multistream, gain and seek priming ([API](opus-decoding.md)) |
| `Mediana.Codecs.Pcm` | Integer/float PCM conversion, G.711 encoding and decoding, and ADPCM decoding |
| `Mediana.Codecs.Vorbis` | Managed Vorbis I PCM, all floors/residues, multichannel coupling and indexed seek ([API](vorbis-decoding.md)) |

## Video codecs

| Package | Purpose |
| --- | --- |
| `Mediana.Codecs.Av1` | Managed Main, High and Professional decoding and eight-bit Main intra and single-reference inter encoding ([coverage](../src/Mediana.Codecs.Av1/README.md)) |
| `Mediana.Codecs.Dv` | Managed PAL and NTSC DV25 video decode and AVI seeking ([API](dv.md)) |
| `Mediana.Codecs.Ffv1` | Managed planar 8-bit FFV1 versions 0, 1 and 3 with indexed AVI seeking ([API](avi.md)) |
| `Mediana.Codecs.H264` | AVC and Annex B decoding, native monochrome and planar colour output, and Constrained Baseline/Main encoding ([API](video-guide.md#decoding-h264)) |
| `Mediana.Codecs.Hevc` | Managed Main/Main10 I/P/B decoding, native ten-bit frames and indexed seeking ([API](hevc-decoding.md)) |
| `Mediana.Codecs.HuffYuv` | Managed classic HuffYUV decoding in AVI with native 4:2:2 and RGBA output ([API](huffyuv.md)) |
| `Mediana.Codecs.Lagarith` | Managed Lagarith in AVI with native GBR, alpha and YUV output ([API](lagarith.md)) |
| `Mediana.Codecs.Mpeg2` | MPEG-2 Simple, Main and 4:2:2 profile frame and field decoding ([coverage](formats/coverage-mpeg-and-other-inter-frame-video.md#mpeg2-main)) |
| `Mediana.Codecs.Mpeg4Visual` | Managed MPEG-4 Part 2 I/P/B video, half/quarter-pixel motion and indexed AVI/MP4 seeking ([API](mpeg4-visual.md)) |
| `Mediana.Codecs.ProRes` | Six ProRes profiles, MOV decoding and full alpha precision; [details](prores.md) |
| `Mediana.Codecs.Vc3` | Managed DNxHD and DNxHR decoding in native planar YUV or GBR ([API](vc3.md)) |
| `Mediana.Codecs.Theora` | Managed Theora video, native planar sampling and indexed Ogg seeking ([API](theora.md)) |
| `Mediana.Codecs.UtVideo` | Managed classic Ut Video with native planar YUV, GBR and alpha output ([API](ut-video.md)) |
| `Mediana.Codecs.Vp8` | Managed VP8 video, planar references and indexed WebM seeking ([API](vp8.md)) |
| `Mediana.Codecs.Vp9` | Managed VP9 profiles 0–3, native planar precision, scaled references and indexed WebM seeking ([API](vp9.md)) |

## Documents and 3D

| Package | Purpose |
| --- | --- |
| `Mediana.Documents` | Lazy Unicode text blocks, structural paths, part selection and output budgets |
| `Mediana.Documents.Excel` | Single stream API for XLS and XLSX ([API](documents.md#sequential-spreadsheets)) |
| `Mediana.Documents.OpenXml` | Bounded OPC packages, relationships and content-type document/model preview routing |
| `Mediana.Documents.Pdf` | PDF page geometry, managed parsing/rendering and decoded image extraction |
| `Mediana.Documents.Presentation` | PresentationML slide reading, direct Drawing rasterization and text extraction ([API](documents.md)) |
| `Mediana.Documents.Spreadsheets` | Typed sheets, rows, cells, date systems and cached formula contracts |
| `Mediana.Documents.Word` | DOCX styles, pagination and direct page rasterization ([API](word-rendering.md)) |
| `Mediana.Documents.Xls` | Independent CFB/BIFF8 workbook reader with typed cells and cached formula results |
| `Mediana.Documents.Xlsx` | Sequential SpreadsheetML reading through bounded OPC streams |
| `Mediana.Models.Mesh` | STL, OBJ, 3MF and STEP geometry, 3MF assembly selection and managed 3D previews ([API](mesh.md)) |

## Images and drawing

| Package | Purpose |
| --- | --- |
| `Mediana.Codecs.Bmp` | BMP palettes, bitfields and RLE; ICO/CUR PNG/DIB entries with alpha ([API](raster-decoding.md)) |
| `Mediana.Codecs.Gif` | GIF LZW, interlace, transparency, disposal and timed animation ([API](raster-decoding.md)) |
| `Mediana.Codecs.Jbig2` | Packed monochrome pages, globals and optional RGBA expansion |
| `Mediana.Codecs.Jpeg` | Sequential/progressive Huffman JPEG, grayscale/RGB pixels, restart intervals and explicit source interpretation ([API](jpeg.md)) |
| `Mediana.Codecs.Jpeg2000` | JP2/J2K integer components with native precision and optional RGBA conversion |
| `Mediana.Codecs.OpenExr` | OpenEXR still images and linear samples ([API](openexr.md)) |
| `Mediana.Codecs.Png` | Static PNG decoding to RGBA32 and sRGB encoding to owned buffers or bounded asynchronous streams ([API](png.md)) |
| `Mediana.Codecs.Pnm` | Portable anymap and floating-point raster images ([API](pnm.md)) |
| `Mediana.Codecs.Qoi` | Quite OK Image decoding and encoding ([API](qoi.md)) |
| `Mediana.Codecs.Tga` | TGA true-color, indexed and grayscale images ([API](tga.md)) |
| `Mediana.Codecs.Tiff` | TIFF/BigTIFF strips, tiles, pages and compression; TIFF-based RAW metadata ([API](raster-decoding.md)) |
| `Mediana.Codecs.Webp` | VP8/VP8L decoding/encoding, alpha, ICC/EXIF/XMP and WebP animation ([API](webp.md)) |
| `Mediana.Drawing` | Managed 2D paths, shared scenes/effects, font outlines, clipping, compositing and RGBA surfaces |
| `Mediana.Drawing.Emoji.Fluent` | Optional compressed Microsoft Fluent Flat emoji and reusable inline graphics ([API](emoji.md)) |
| `Mediana.Images.Apk` | Android launcher icons from compiled APKs ([API](image-guide.md#apk-launcher-icons)) |
| `Mediana.Images.Heif` | HEIC item graphs, intra HEVC, grids, transforms and alpha |
| `Mediana.Images.Metadata` | JPEG and TIFF-based RAW metadata and embedded previews ([API](raster-decoding.md)) |
| `Mediana.Images.Svg` | SVG paths, styles, text, masks, filters and embedded PNG |
| `Mediana.Images.Tgs` | TGS/Lottie 2D keyframes and lazy timed raster frames |
| `Mediana.Imaging` | Shared embedded-image decoding and sRGB preparation |

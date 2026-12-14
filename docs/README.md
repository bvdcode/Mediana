# Mediana documentation

[Project README](../README.md) · [CLI downloads](https://github.com/bvdcode/Mediana/releases/latest) · [NuGet](https://www.nuget.org/packages/Mediana/)

## Get started

| Guide | What it covers |
| --- | --- |
| [Command line](cli.md) | Install, inspect, convert, extract, and update |
| [Library integration](library-guide.md) | Module registration, byte sources, time, and buffer ownership |
| [NuGet packages](packages.md) | All library modules, grouped by use case |
| [Format coverage](formats/README.md) | Supported formats and status for reading, decoding, rendering, encoding, and writing |

## Recipes and APIs

| Area | Tasks and references |
| --- | --- |
| Audio | [Reading and processing](audio-guide.md) · [Seeking](audio-seeking.md) · [Waveforms](audio-waveform.md) · [AAC encoding](aac-encoding.md) · [MP3 encoding](mp3-encoding.md) |
| Playback | [Drive audio and video from an application clock](playback.md) |
| Video and containers | [Reading, decoding, encoding, and previews](video-guide.md) · [Indexed operations](media-capabilities.md) · [Frame timing](video-frame-presentation.md) · [HDR previews](hdr-previews.md) |
| Live cameras | [Motion JPEG over HTTP and live A/V playback](live-media.md) |
| HLS and transport | [MPEG-TS and HLS recipes](streaming-guide.md) · [On-demand HLS](hls-on-demand.md) · [HLS encoding](hls-encoding.md) · [Round-trip validation](hls-codec-roundtrip.md) |
| Images and animation | [Image decoding and APK icons](image-guide.md) · [Raster codecs](raster-decoding.md) · [SVG](svg.md) · [TGS/Lottie](tgs.md) · [Color profiles](icc-color.md) |
| Documents | [Presentations, spreadsheets, and text](documents.md) · [Word](word-rendering.md) · [PDF](pdf.md) · [Fonts](fonts.md) |
| 3D | [Mesh import and rendering](mesh.md) |

## Internals and development

- [Media operations](media-operations.md) and [processing](media-processing.md) describe the shared entry points for application developers.
- [Architecture](architecture.md) covers module boundaries and stream contracts.
- [Build, test, and publish](building.md) covers the SDK, fixtures, Native AOT, packaging, and CI.
- [Benchmarks](performance/README.md) compare named implementations by CPU time, elapsed time, and peak resident memory. See also [compression measurements](compression-performance.md) and [rendering coverage](rendering-coverage.md).

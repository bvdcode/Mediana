# Mediana

[![NuGet](https://img.shields.io/nuget/v/Mediana.svg)](https://www.nuget.org/packages/Mediana/)
[![Build](https://github.com/bvdcode/Mediana/actions/workflows/publish-release.yml/badge.svg?branch=main)](https://github.com/bvdcode/Mediana/actions/workflows/publish-release.yml)
[![CLI release](https://img.shields.io/github/v/release/bvdcode/Mediana?label=CLI)](https://github.com/bvdcode/Mediana/releases/latest)
[![MIT License](https://img.shields.io/github/license/bvdcode/Mediana)](https://github.com/bvdcode/Mediana/blob/main/LICENSE)

Mediana is a managed multimedia library for .NET 11 and a standalone command-line
tool. Use it to inspect and convert audio and video, render images and documents,
or package streams for HLS. The media pipeline runs in C# without FFmpeg or native
media libraries.

## Download and run

Get the standalone CLI for Windows x64, Linux x64, or Apple Silicon from the
[latest release](https://github.com/bvdcode/Mediana/releases/latest). The downloads
include the runtime. Rename the executable to `mediana` on Linux or macOS and run
`chmod +x mediana`. On Windows, rename it to `mediana.exe` and use `.\mediana.exe`.

```sh
./mediana probe input.mp4
./mediana -i audio.mp3 output.wav
./mediana -i video.mp4 preview.png --time-ms 250
```

See the [CLI guide](https://github.com/bvdcode/Mediana/blob/main/docs/cli.md) for
more commands, platform requirements, and updates.

## Use the library

```sh
dotnet add package Mediana
```

Register the containers, codecs, and encoders your application needs with
`MediaEngineBuilder`. The [library guide](https://github.com/bvdcode/Mediana/blob/main/docs/library-guide.md)
shows how to compose a pipeline. You can also install standalone components
directly.

## Benchmarks

Whole-operation measurements from November 6, 2026 using Mediana Native AOT
revision `8ce82257` on an Intel Core i5-12450H with two performance cores per
process. CPU is user plus system time. Memory is peak resident process memory.

| Workload | Compared with | Mediana CPU / peak RSS | Reference CPU / peak RSS |
| --- | --- | ---: | ---: |
| Encode a 2560 × 2560 RGBA image to lossless WebP | `cwebp` 1.3.2 | 1.231 s / 146 MB | 3.508 s / 212 MB |
| Decode a 596-second stereo FLAC to PCM16 WAVE | FFmpeg 6.1.1 | 2.610 s / 28 MB | 0.689 s / 54 MB |
| Package a 30-minute AVC/AAC MP4 as MPEG-TS HLS | FFmpeg 6.1.1 | 4.446 s / 53 MB | 2.004 s / 96 MB |
| Decode and hash 43,201 frames of 720p H.264 | FFmpeg 6.1.1 | 415.131 s / 102 MB | 232.315 s / 103 MB |

[Full benchmark table](https://github.com/bvdcode/Mediana/blob/main/docs/performance/README.md) ·
[H.264 decode and transcode](https://github.com/bvdcode/Mediana/blob/main/docs/video-guide.md#h264-benchmarks) ·
[Measurement setup and versions](https://github.com/bvdcode/Mediana/blob/main/docs/performance/results/2026-11-06-expanded/README.md)

## Documentation

| I want to… | Start here |
| --- | --- |
| Choose a NuGet module | [Package catalog](https://github.com/bvdcode/Mediana/blob/main/docs/packages.md) |
| Check which formats and operations work | [Format coverage](https://github.com/bvdcode/Mediana/blob/main/docs/formats/README.md) |
| Decode or convert media and create HLS streams | [Audio](https://github.com/bvdcode/Mediana/blob/main/docs/audio-guide.md) · [Video](https://github.com/bvdcode/Mediana/blob/main/docs/video-guide.md) · [Streaming](https://github.com/bvdcode/Mediana/blob/main/docs/streaming-guide.md) |
| Work with images, documents, or 3D models | [Images and APK icons](https://github.com/bvdcode/Mediana/blob/main/docs/image-guide.md) · [Documents](https://github.com/bvdcode/Mediana/blob/main/docs/documents.md) · [3D models](https://github.com/bvdcode/Mediana/blob/main/docs/mesh.md) |
| Build from source or read the architecture | [Build and test](https://github.com/bvdcode/Mediana/blob/main/docs/building.md) · [Architecture](https://github.com/bvdcode/Mediana/blob/main/docs/architecture.md) |

The [documentation index](https://github.com/bvdcode/Mediana/blob/main/docs/README.md)
also links to API references, supported subsets, and performance results.

[MIT License](https://github.com/bvdcode/Mediana/blob/main/LICENSE)

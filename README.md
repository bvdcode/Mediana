# Mediana

[![NuGet](https://img.shields.io/nuget/v/Mediana.svg)](https://www.nuget.org/packages/Mediana/)
[![Build](https://github.com/bvdcode/Mediana/actions/workflows/publish-release.yml/badge.svg?branch=main)](https://github.com/bvdcode/Mediana/actions/workflows/publish-release.yml)
[![CLI release](https://img.shields.io/github/v/release/bvdcode/Mediana?label=CLI)](https://github.com/bvdcode/Mediana/releases/latest)
[![MIT License](https://img.shields.io/github/license/bvdcode/Mediana)](https://github.com/bvdcode/Mediana/blob/main/LICENSE)

**Thank you** to everyone who uses Mediana, reports issues, and contributes fixes.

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

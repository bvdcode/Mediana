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
dotnet add package Mediana.Auto
```

```csharp
using Mediana;

await using FileStream source = File.OpenRead("input.mp4");
MediaInfo info = await MediaFile.ProbeAsync(source);
await using FileStream preview = File.Create("frame.png");
await MediaFile.ExtractFrameAsync(source, preview, TimeSpan.FromSeconds(1));
```

[Automatic file operations](https://github.com/bvdcode/Mediana/blob/main/docs/automatic-files.md)
also cover conversion, playlists and on-demand HLS segments. For explicit module
selection, install `Mediana` and follow the
[library guide](https://github.com/bvdcode/Mediana/blob/main/docs/library-guide.md).

## Benchmarks

December 1, 2026 · Intel Core i5-12450H, one P core · Ubuntu 24.04 x64 ·
.NET 11 Native AOT (`47003aa3`).

| Workload | Compared with | Mediana CPU / peak RSS | Reference CPU / peak RSS | Elapsed Δ |
| --- | --- | ---: | ---: | ---: |
| Decode and hash 360 frames of 720p H.264 | FFmpeg 6.1.1 | 1.986 s / 35 MB | 2.409 s / 80 MB | −17.6% |
| Encode 72 frames to 720p Main/CABAC at QP26 | FFmpeg 6.1.1 / libx264 `veryfast` | 0.978 s / 25 MB | 0.386 s / 81 MB | +146.3% |

Cold six-second AVC/AAC → fMP4 HLS transcodes on the same system with
two physical cores (`7f447bdb`). The reference is FFmpeg 6.1.1 with libx264
`veryfast`. Each pair is within 0.2 dB PSNR.

| Workload | Mediana elapsed / CPU / peak RSS | FFmpeg elapsed / CPU / peak RSS |
| --- | ---: | ---: |
| Synthetic, scaled to 1280×720 at 24 fps | 2.020 s / 3.692 s / 79 MiB | 1.834 s / 3.298 s / 186 MiB |
| Synthetic, native 1920×1080 at 24 fps | 2.543 s / 4.294 s / 92 MiB | 2.627 s / 4.841 s / 296 MiB |
| Phone recording, 1080×1920 at 30 fps | 5.711 s / 10.204 s / 161 MiB | 5.053 s / 9.111 s / 304 MiB |

The landscape rows use four pairs on efficiency cores. The phone row uses two
low-background pairs on performance cores.

[All six HLS runs and their size and quality measurements](https://github.com/bvdcode/Mediana/blob/main/docs/performance/results/2026-12-01-hls/README.md) ·
[Benchmarks for all measured workloads](https://github.com/bvdcode/Mediana/blob/main/docs/performance/README.md) ·
[Short H.264 setup and output checks](https://github.com/bvdcode/Mediana/blob/main/docs/performance/results/2026-12-01-h264/README.md) ·
[Fast/CABAC vs x264 at measured PSNR](https://github.com/bvdcode/Mediana/blob/main/docs/performance/results/2026-12-01-cabac/README.md)

### CPU 3D rendering

The [Spot turntable benchmark](benchmarks/Mediana.MeshBenchmarks/README.md) renders
a 5,856-triangle model with filtered shadows and ambient occlusion entirely in
.NET. It includes the animation, frame timings, CPU and memory results, and the
command to reproduce the run.

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="benchmarks/Mediana.MeshBenchmarks/results/2026-12-14/screenshot.png">
  <img src="benchmarks/Mediana.MeshBenchmarks/results/2026-12-14/spot-window.webp" alt="Spot rotating in a fixed view with measured frame times and render throughput">
</picture>

## Documentation

| I want to… | Start here |
| --- | --- |
| Choose a NuGet module | [Package catalog](https://github.com/bvdcode/Mediana/blob/main/docs/packages.md) |
| Check which formats and operations work | [Format coverage](https://github.com/bvdcode/Mediana/blob/main/docs/formats/README.md) |
| Configure input validation and warnings | [Input compatibility](https://github.com/bvdcode/Mediana/blob/main/docs/input-compatibility.md) |
| Decode or convert media and create HLS streams | [Audio](https://github.com/bvdcode/Mediana/blob/main/docs/audio-guide.md) · [Video](https://github.com/bvdcode/Mediana/blob/main/docs/video-guide.md) · [Streaming](https://github.com/bvdcode/Mediana/blob/main/docs/streaming-guide.md) |
| Work with images, documents, or 3D models | [Images and APK icons](https://github.com/bvdcode/Mediana/blob/main/docs/image-guide.md) · [Documents](https://github.com/bvdcode/Mediana/blob/main/docs/documents.md) · [3D models](https://github.com/bvdcode/Mediana/blob/main/docs/mesh.md) |
| Build from source or read the architecture | [Build and test](https://github.com/bvdcode/Mediana/blob/main/docs/building.md) · [Architecture](https://github.com/bvdcode/Mediana/blob/main/docs/architecture.md) |

The [documentation index](https://github.com/bvdcode/Mediana/blob/main/docs/README.md)
also links to API references, supported subsets, and performance results.

[MIT License](https://github.com/bvdcode/Mediana/blob/main/LICENSE)

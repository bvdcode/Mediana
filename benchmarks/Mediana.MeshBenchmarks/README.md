# Mesh turntable benchmark

Render Keenan Crane's Spot through `Mediana.Models.Mesh` in a single process.
The bundled triangulated OBJ is the original CC0 model from the
[3D Model Repository](https://www.cs.cmu.edu/~kmcrane/Projects/ModelRepository/index.html#spot).
Its SHA-256 is `0738b5e8608fed74e5e8c7aa8dd0af97b4b74f9f6cbf7aac84cd7e40b2e44a75`.

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="results/2026-12-13/screenshot.png">
  <img src="results/2026-12-13/spot-window.webp" alt="Spot rotating beside the measured render throughput and scene settings">
</picture>

[Window recording](results/2026-12-13/spot-window.webp) ·
[Still image](results/2026-12-13/screenshot.png) ·
[Browser report](results/2026-12-13/index.html) ·
[Raw measurements](results/2026-12-13/measurements.tsv)

## Run

From the repository root with the SDK in `global.json`:

```sh
dotnet run -c Release --project benchmarks/Mediana.MeshBenchmarks -- measure
dotnet run -c Release --project benchmarks/Mediana.MeshBenchmarks -- measure 512 2 -1 120
dotnet run -c Release --project benchmarks/Mediana.MeshBenchmarks -- preview artifacts/mesh
```

The optional measure arguments are canvas side in pixels, samples per axis,
maximum shading workers, and measured frames per revolution. The defaults are
`384 1 -1 180`, where `-1` uses .NET's default parallel scheduling. `preview`
exports a PNG and a WebP loop using the 384 × 384 render settings.

Build the same harness for Native AOT on Linux x64:

```sh
dotnet publish benchmarks/Mediana.MeshBenchmarks -c Release -r linux-x64 \
  -p:PublishAot=true -p:IlcTreatWarningsAsErrors=true -o artifacts/mesh-aot
./artifacts/mesh-aot/Mediana.MeshBenchmarks measure
```

To measure both cases, run the Release binaries directly with the default
runtime settings:

```sh
dotnet build benchmarks/Mediana.MeshBenchmarks -c Release -o artifacts/mesh-jit
dotnet artifacts/mesh-jit/Mediana.MeshBenchmarks.dll measure
dotnet artifacts/mesh-jit/Mediana.MeshBenchmarks.dll measure 512 2 -1 120
./artifacts/mesh-aot/Mediana.MeshBenchmarks measure
./artifacts/mesh-aot/Mediana.MeshBenchmarks measure 512 2 -1 120
```

## What each frame computes

The model's original Y-up coordinates are oriented Z-up. The model turns
through one complete revolution about its vertical axis at evenly spaced angles.
Every measured frame rebuilds the posed geometry and orthographic framing,
runs the main depth rasterizer and 512 × 512 shadow map, then shades visible
samples using three studio lights, a weighted 5 × 5 shadow filter and
screen-space ambient occlusion with eight directions and three distances.
The renderer tone maps and resolves samples into an RGBA image.
This uses the normal managed CPU path of the library.

The timer covers each full render and disposal. One parsed mesh, prepared
rotation options and one pooled allocator are shared across frames. Each
process warms up at 32 evenly spaced angles. The timed interval excludes
OBJ parsing, rotation-option construction, PNG/WebP encoding and presentation.
FPS is rendered frames divided by elapsed time. P95 is the nearest-rank
95th percentile frame latency. CPU time and managed allocations are measured
for the whole process during the timed interval, including shading workers.
Peak RSS is the process high-water mark sampled before any export, including
model loading and warm-up.

## Results

Ubuntu 24.04 x64, Intel Core i5-12450H (8 physical cores, 12 logical CPU IDs),
.NET 11.0.0, renderer source at `66d13c6d`. Each row is the median of three
fresh processes with access to CPU IDs 0–11, normal .NET scheduling, and
alternating JIT and AOT order. The shared environment had an aggregate CPU
quota equivalent to 11.75 logical CPUs. The 384 × 384 case measures 180
frames and the 512 × 512 case measures 120. Shadows and ambient occlusion are
active in both.

| Runtime | Canvas | Samples/pixel | FPS | Mean ms | P95 ms | CPU ms/frame | Managed KiB/frame | Peak RSS MiB |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| JIT | 384 × 384 | 1 | 96.9 | 10.32 | 13.74 | 29.72 | 6.01 | 55.1 |
| Native AOT | 384 × 384 | 1 | 93.5 | 10.70 | 13.82 | 35.20 | 6.04 | 26.0 |
| JIT | 512 × 512 | 4 | 28.0 | 35.68 | 50.98 | 166.75 | 6.82 | 68.6 |
| Native AOT | 512 × 512 | 4 | 23.3 | 42.93 | 57.28 | 234.52 | 6.96 | 39.5 |

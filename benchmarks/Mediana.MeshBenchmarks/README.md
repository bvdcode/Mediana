# Mesh turntable benchmark

Render Keenan Crane's Spot through `Mediana.Models.Mesh` in a single process.
The bundled triangulated OBJ is the original CC0 model from the
[3D Model Repository](https://www.cs.cmu.edu/~kmcrane/Projects/ModelRepository/index.html#spot).
Its SHA-256 is `0738b5e8608fed74e5e8c7aa8dd0af97b4b74f9f6cbf7aac84cd7e40b2e44a75`.

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="results/2026-12-14/screenshot.png">
  <img src="results/2026-12-14/spot-window.webp" alt="Spot rotating beside the measured render throughput and scene settings">
</picture>

[Window recording](results/2026-12-14/spot-window.webp) ·
[Still image](results/2026-12-14/screenshot.png) ·
[Browser report](results/2026-12-14/index.html) ·
[Frame timings](results/2026-12-14/frames.tsv) ·
[Raw measurements](results/2026-12-14/measurements.tsv)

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
runs this benchmark, writes the ordered measurements to `frames.tsv`, then
renders the same angles again for the PNG and WebP exports.

The recording uses the first 384 × 384 JIT run. It shows every other pose
from the 180-frame trace. The angle and frame time correspond to the displayed
pose. Throughput is the number of renders in each consecutive group of ten
divided by their total render time. Mean CPU time and peak RSS cover the run.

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
`MeshFraming.BoundingSphere` keeps the pivot at the center of the canvas
and fixes the scale of both the camera and shadow map throughout the turn.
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
.NET 11.0.0, renderer source at `07e3ebbc`. Each row is the median of three
fresh processes with access to CPU IDs 0–11, normal .NET scheduling, and
alternating JIT and AOT order. The shared environment had an aggregate CPU
quota equivalent to 11.75 logical CPUs. The 384 × 384 case measures 180
frames and the 512 × 512 case measures 120. Shadows and ambient occlusion are
active in both. Other workloads shared the machine. The 512 × 512 JIT runs
ranged from 17.7 to 45.5 FPS. The fixed view changes how many pixels the
model covers, so these timings are specific to this framing.

| Runtime | Canvas | Samples/pixel | FPS | Mean ms | P95 ms | CPU ms/frame | Managed KiB/frame | Peak RSS MiB |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| JIT | 384 × 384 | 1 | 135.4 | 7.39 | 9.77 | 20.76 | 6.09 | 57.1 |
| Native AOT | 384 × 384 | 1 | 129.8 | 7.71 | 10.37 | 23.93 | 6.15 | 26.1 |
| JIT | 512 × 512 | 4 | 35.6 | 28.10 | 36.94 | 116.19 | 6.63 | 70.6 |
| Native AOT | 512 × 512 | 4 | 35.4 | 28.25 | 36.53 | 137.42 | 6.72 | 39.6 |

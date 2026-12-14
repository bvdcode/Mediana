# Mesh loading and previews

`Mediana.Models.Mesh` reads STL, OBJ, 3MF and STEP geometry and renders managed CPU
previews. It uses Mediana's shared drawing, OPC package and frame contracts. It
has no Render.NET package dependency, native graphics dependency, GPU requirement
or external renderer process. The mesh renderer originates from the MIT-licensed
Render.NET Mesh module.

## CLI

```text
mediana -i model.stl preview.png
mediana -i model.obj preview.png
mediana -i assembly.3mf preview.png
mediana -i part.step preview.png
mediana probe model.stl
```

Input is recognized by content, including files with an arbitrary extension.
Binary STL recognition checks the complete byte length against its triangle
count. The common image registry receives the input length; decoding a sequential
source of unknown length finishes recognition after bounded input reading. A
`solid` header alone does not distinguish binary and ASCII STL. OBJ recognition
uses a bounded UTF-8 text prefix.

3MF shares one OPC registration with Word documents. Root relationship type and
main-part content type select the decoder, independently of ZIP member ordering
or filename extensions. Multiple registered roots, mismatched relationship/content
types, external resources and ambiguous package part names are rejected. OPC
part-name matching is case insensitive, retaining the stored spelling.

The default preview is 512 × 512 pixels with a transparent background. Model
probing reports this as a **preview canvas**, rather than an intrinsic image
size. It does not rasterize the model. Probe recognition and basic package/XML
inspection do not validate every triangle or guarantee successful rendering.

## Library

```csharp
using Mediana.Codecs.Png;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Drawing;
using Mediana.Models.Mesh;

TriangleMesh mesh = await MeshReader.ReadFileAsync("model.obj", cancellationToken);
MediaBufferAllocator allocator = new(256L * 1024 * 1024);
MeshRenderOptions options = new()
{
    Width = 800,
    Height = 600,
    Supersampling = 2,
    ShadowMapSize = 1024
};
using PixelBuffer pixels = MeshRenderer.Render(mesh, options, cancellationToken, allocator);
using VideoFrame frame = pixels.PublishVideoFrame(cancellationToken);
await using FileStream output = File.Create("preview.png");
await PngEncoder.EncodeAsync(frame, output, allocator, cancellationToken);
```

Format-specific readers expose their own limits and leave caller streams open.
When reading an already-open `OpenXmlPackage`, archive, cumulative XML and input
budgets belong to that package's owner. `ThreeMfReaderOptions` still controls
geometry expansion and per-model part bytes; it does not replace the owner's
package/XML limits. Complete-memory overloads borrow encoded storage during parsing; returned models
own independent geometry. Public `TriangleMesh` constructors copy caller geometry.
Internal reader results transfer their final arrays without another complete
vertex/index/normal copy. Its memory views are read-only by contract. A mesh can
be reused by concurrent renders with independent camera and material options.

For a turntable, set `Framing = MeshFraming.BoundingSphere` and vary
`ModelRotation`. The center of the indexed model's bounding box stays at
the center of the image. The distance to the farthest referenced vertex
sets a constant scale for the view and shadow map across all orientations.
The default `MeshFraming.ProjectedBounds` fits each pose individually.

3MF selection is explicit:

```csharp
await using FileStream input = File.OpenRead("assembly.3mf");
ThreeMfDocument document = await ThreeMfReader.ReadAsync(input, cancellationToken: cancellationToken);
TriangleMesh completeBuild = document.CreateBuildMesh(cancellationToken);
TriangleMesh instance = document.CreateBuildItemMesh(0, cancellationToken);
TriangleMesh resource = document.CreateObjectMesh(1, cancellationToken: cancellationToken);
```

`CreateObjectMesh` accepts the model part for cross-part object IDs. Root build,
component and unit transforms are applied to selected geometry; object selection
without a root build transform remains distinct. Empty builds require explicit
object selection. `ReadThumbnailAsync` extracts an embedded PNG/JPEG separately;
a package thumbnail is never substituted for a geometry render.

For registered previews, add `MeshImageDecoder` for STL, OBJ and STEP and
`OpenXmlImageDecoder([new ThreeMfPageDecoder()])` for 3MF. Include `WordPageDecoder`
in the same OPC decoder when accepting DOCX. Registering two independent ZIP
signature decoders would be ambiguous. Library callers can configure each
reader and the `MeshRenderOptions` used by its preview adapter.

## Implemented scope

| Area | Behavior |
| --- | --- |
| STL | Binary and ASCII triangles, UTF-8 BOM, multiple solids, finite coordinates, count/length checks and reconstructed normals |
| OBJ | Indexed polygon geometry, negative indices, planar concave polygon triangulation, continuations, source normals and smoothing groups; all objects/groups combined |
| 3MF | Core resources, build instances, nested components, unit conversion to millimetres, mirrored winding and Production Extension model-part references |
| STEP | Single-part AP242 tessellated geometry and planar, straight-edged manifold B-rep parts in AP203, AP214 and AP242 |
| Camera and geometry | Orthographic framing, padding, model rotation, source/generated normals and crease smoothing |
| Lighting | Configurable surface color, roughness, metallic fraction and exposure; studio lights, filtered shadows, ambient occlusion and tone mapping |
| Output | Supersampled straight-alpha sRGB RGBA, transparent or configured background, owned frames and PNG through the existing codec |

OBJ texture-coordinate syntax is checked but UVs are not retained. MTL files,
source textures/material colors, textured PBR, general 3D scenes, perspective
cameras, animation, glTF/FBX/PLY, broader CAD and BIM, point clouds and model writing remain
separate tasks. The renderer uses the caller's uniform surface material.

## CAD preview coverage

STEP Part 21 (`.step`, `.stp`) is a text exchange format. The
`ISO-10303-21;` marker identifies the physical file format. The
`FILE_SCHEMA` header identifies the application protocol. `StepReader` indexes
entity records in a bounded, inline DATA section and returns triangles in
millimetres. `StepReaderOptions` bounds encoded bytes, entity count, positions
and triangles. Length units can be SI metres with a supported prefix or a
length measure referring directly to one of those SI units.
`StepReader.ReadAsync` leaves the input stream open.

- AP242 tessellated shape representations accept triangle lists, strips and
  fans, with optional point maps and shared or per-point normals. The reader
  uses the part's supported tessellated representation when both kinds are
  present. Annotation geometry is outside the preview.
- AP203, AP214 and AP242 advanced B-rep shape representations accept manifold
  solids with planar faces and straight edge loops, including polygonal holes.
  Direct lines and straight 3D curves wrapped in `SURFACE_CURVE` or
  `INTERSECTION_CURVE` are accepted. Closed shells check opposite edge uses,
  and each planar face supports up to 256 edges.
- Assembly placement, curved faces and edges, general faceted/surface
  representations, external files and STEP writing
  remain outside this subset. Unsupported geometry fails before rendering.

Verified geometry includes the STEP Tools AP203 block and Open CASCADE AP214
cube (12 triangles each), the NIST FTC-08 AP242 tessellated part (3,368
triangles) and a planar solid with a square through hole. The three public
parts produce byte-identical PNG files in managed and Linux x64 Native AOT
CLI builds. The NIST AP242 curved B-rep and u-blox AP214 assembly exercise
unsupported paths.
[STEP Part 21](https://www.steptools.com/stds/step/IS_final_p21e3.html)
· [Tessellated geometry practices](https://www.mbx-if.org/home/wp-content/uploads/2024/05/rec_prac_3dtess_geo_v11.pdf)
· [AP203 block](https://www.steptools.com/docs/stpfiles/ap203/index.html)
· [AP214 cube](https://github.com/jeromerobert/jCAE/blob/master/occjava/test/input/cube.stp)
· [NIST STEP examples](https://www.nist.gov/services-resources/software/step-file-analyzer-and-viewer)
· [u-blox AP214 assembly](https://github.com/u-blox/3D-Step-Models-Library/blob/master/POS/SAM_AP214.STEP)

| Format | Content observed in public samples | Preview scope |
| --- | --- | --- |
| KOMPAS-3D `.m3d` | Two v24 parts use ZIP with `FileInfo` declaring `Kompas.m3d`, and separate `Contents` and `Preview` entries. | Embedded preview first. Use STEP export when geometry is needed. |
| KOMPAS-3D `.a3d` | The v24 assembly uses the same ZIP layout and declares `Kompas.a3d`. | Embedded preview works on a single file. Geometry needs assembly placement and resolution of referenced parts. |
| KOMPAS-3D `.cdw` | The v24 drawing declares `Kompas.cdw` and includes an embedded preview. | Thumbnail extraction or preview from a PDF export. Drawing fidelity belongs to a 2D renderer. |
| SOLIDWORKS `.sldprt` | The 2011 part is a Compound File Binary container. The 2022 part uses a different, proprietary container with named DEFLATE streams. Both have `PreviewPNG`. | Embedded PNG is viable for the observed variants. Use STEP export for geometry. |

The TIFF previews extracted from the four KOMPAS-3D samples and the PNG
previews extracted from the two SOLIDWORKS samples decode through Mediana.
The KOMPAS-3D and SOLIDWORKS source documents have no registered decoder. The KOMPAS-3D ZIPs
currently reach the general OPC probe and fail package validation.
[KOMPAS-3D examples](https://github.com/turovnikoff/kompas-3d-viewer/tree/ba6cbc74ebbf50db6c469baeac4154b95d56d47c/examples)
· [KOMPAS-3D export](https://help.ascon.ru/KOMPAS/23/ru-RU/990_glava123_obmen_informaciej_.html)
· [SOLIDWORKS test parts](https://github.com/blussyya/sldprt-format-research/tree/93b49335cfcd8b47e93878a0d9935c376a86169d/samples)

3MF package validation runs before geometry parsing. A missing ZIP
end-of-central-directory record raises `InvalidDataException` (CLI exit 4).
A valid package declaring a required geometry extension such as Beam Lattice
raises `NotSupportedException` (CLI exit 3).
[3MF Core specification](https://github.com/3MFConsortium/spec_core)
· [Beam Lattice conformance case](https://github.com/3MFConsortium/test_suites/blob/master/suite7_beam/positive_test_cases/P_BXX_2003_02.3mf)

## Ownership, limits and scheduling

Prepared positions, corner/face normals, smoothing adjacency, projected vertices,
sample normals, depth maps, shadow maps and final RGBA storage are charged to the
supplied `MediaBufferAllocator`. Disposal, cancellation and failures release all
owned render storage. After `Render` returns, only the output pixel allocation
remains charged. `PublishVideoFrame` transfers that storage without an image copy;
frame leases keep it alive after the pixel owner is disposed.

Without an explicit allocator, `MaximumWorkingBytes` bounds live render buffers.
A supplied allocator defines the shared live-buffer budget. Source models, encoded
input, parser collections/XML trees, object overhead and PNG stream storage are
separate from that render-buffer accounting. Reader byte, vertex, triangle,
object, instance, XML and nesting limits bound their corresponding work; they do
not establish a whole-process memory cap.

Smoothing collects up to 64 adjacent corners per vertex position and accumulates
their face contributions in source order. Positions with more than 64 corners
use the individual face normals. The main depth pass and shadow map process
four horizontal samples at a time on CPUs with 128-bit SIMD. The remaining
samples use the same scalar coverage and depth rules. At equal depth the
first triangle retains the sample. Ambient occlusion samples eight screen-space
directions at three distances and evaluates four directions together on CPUs
with 128-bit SIMD.
`MaximumDegreeOfParallelism` controls row shading; the default is the runtime's
parallel policy. Geometry preparation and triangle rasterization are sequential.
Concurrent calls share no model mutation or render scratch state.

## Validation and specifications

Authored reader tests cover malformed/truncated inputs, finite/index bounds,
concave polygons, normals, smoothing groups, assemblies, transforms, units,
Production references, cycles, external targets, XML entities and explicit limits.
Rendering checks cover depth ordering, extreme scales, padding, rotation, source
normals, shadows/AO, transparent antialiased edges and PNG output. Integration
checks cover byte-source and complete-memory routing, Word/3MF coexistence,
shared allocation failures, cancellation, concurrency, frame ownership and CLI
conversion by content. Release tests pass all 3,413 cases. The strict Linux x64
Native AOT runner exercises the same owned mesh/frame/PNG path. Per-operation
acceptance remains in the
[format checklist](formats/coverage-3d-meshes-and-manufacturing-interchange.md).

CPU, memory and exact-output comparisons with the source renderer are recorded in
[Mesh performance](mesh-performance.md).
The [Spot turntable benchmark](../benchmarks/Mediana.MeshBenchmarks/README.md)
measures full-frame throughput and provides a rendered animation.

The [3MF Core specification](https://github.com/3MFConsortium/spec_core/blob/master/3MF%20Core%20Specification.md)
defines model relationships and content types. The
[Production Extension](https://github.com/3MFConsortium/spec_production) describes
cross-part manufacturing assemblies. OPC part comparison follows the case-folding
semantics also implemented by Microsoft's
[`PackUriHelper`](https://github.com/dotnet/runtime/blob/main/src/libraries/System.IO.Packaging/src/System/IO/Packaging/PackUriHelper.cs).

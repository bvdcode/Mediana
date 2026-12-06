# 3D meshes and manufacturing interchange

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#3d-meshes-and-manufacturing-interchange)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="obj"></a>`obj` | Wavefront OBJ — Polygon geometry, attributes and groups | .obj | R ◐ · V ◐ · W □ | B | Indexed geometry and preview implemented; UVs are not retained, groups are combined and MTL/textures remain separate. [obj-ply](sources.md#obj-ply) | — |
| <a id="mtl"></a>`mtl` | Wavefront MTL — Material library and texture references | .mtl | R □ · W □ | B | Interpret legacy material parameters explicitly when mapping to a renderer. [obj-ply](sources.md#obj-ply) | — |
| <a id="stl-ascii"></a>`stl-ascii` | STL — ASCII triangle mesh | .stl | R ◐ · V ◐ · W □ | B | Reader and CPU preview implemented; model writing remains open. [stl](sources.md#stl) | — |
| <a id="stl-binary"></a>`stl-binary` | STL — Binary triangle mesh | .stl | R ◐ · V ◐ · W □ | B | Reader and CPU preview implemented; recognition checks exact length and triangle count. Facet color extensions are not rendered. [stl](sources.md#stl) | — |
| <a id="ply-ascii"></a>`ply-ascii` | PLY — ASCII elements and properties | .ply | R □ · V □ · W □ | B | Mesh, point and custom-property support need explicit scope. [obj-ply](sources.md#obj-ply) | — |
| <a id="ply-binary-le"></a>`ply-binary-le` | PLY — Binary little-endian | .ply | R □ · V □ · W □ | B | [obj-ply](sources.md#obj-ply) | — |
| <a id="ply-binary-be"></a>`ply-binary-be` | PLY — Binary big-endian | .ply | R □ · V □ · W □ | B | [obj-ply](sources.md#obj-ply) | — |
| <a id="off"></a>`off` | OFF — Object File Format mesh variants | .off .coff .noff | R □ · V □ · W □ | C | [discovery](sources.md#discovery) | — |
| <a id="3mf-core"></a>`3mf-core` | 3MF — Core meshes, objects and build items | .3mf | R ◐ · V ◐ · W □ | B | Geometry, root build, components, transforms and units implemented; material and texture interpretation remains separate. [3mf](sources.md#3mf) | [mesh-preview](../performance/rendering.md#mesh-preview) |
| <a id="3mf-materials"></a>`3mf-materials` | 3MF — Materials/properties and textures | .3mf | R □ · V □ · W □ | B | [3mf](sources.md#3mf) | — |
| <a id="3mf-production"></a>`3mf-production` | 3MF — Production Extension model-part references and assemblies | .3mf | R ◐ · V ◐ · W □ | C | Cross-part component geometry implemented; other Production features require separate evidence. [3mf](sources.md#3mf) | — |
| <a id="amf"></a>`amf` | AMF — Additive manufacturing XML | .amf | R □ · V □ · W □ | C | [discovery](sources.md#discovery) | — |
| <a id="3ds"></a>`3ds` | 3D Studio — Legacy chunked scenes | .3ds | R □ · V □ · W □ | C | [discovery](sources.md#discovery) | — |
| <a id="lwo"></a>`lwo` | LightWave Object — LWO2 / related revisions | .lwo | R □ · V □ · W □ | C | [discovery](sources.md#discovery) | — |

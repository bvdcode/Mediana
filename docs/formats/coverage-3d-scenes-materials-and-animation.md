# 3D scenes, materials and animation

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#3d-scenes-materials-and-animation)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="gltf2-json"></a>`gltf2-json` | glTF — 2.0 JSON with external/data resources | .gltf | R □ · V □ · W □ | B | Initial core coverage must distinguish geometry, PBR materials, cameras, skins, morphs and animation. [gltf](sources.md#gltf) | — |
| <a id="gltf2-glb"></a>`gltf2-glb` | glTF — 2.0 binary GLB package | .glb | R □ · V □ · W □ | B | [gltf](sources.md#gltf) | — |
| <a id="gltf2-materials"></a>`gltf2-materials` | glTF — Registered material/light extensions | .gltf .glb | R □ · V □ · W □ | B | Split transmission, volume, clearcoat, specular, emissive, texture transforms and lights when selected. [gltf](sources.md#gltf) | — |
| <a id="gltf1"></a>`gltf1` | glTF — Legacy 1.0 scenes | .gltf .glb | R □ · V □ · W □ | C | [gltf](sources.md#gltf), [discovery](sources.md#discovery) | — |
| <a id="collada14"></a>`collada14` | COLLADA — 1.4 interchange documents | .dae | R □ · V □ · W □ | B | [collada](sources.md#collada) | — |
| <a id="collada15"></a>`collada15` | COLLADA — 1.5 interchange documents | .dae | R □ · V □ · W □ | C | [collada](sources.md#collada) | — |
| <a id="fbx-binary"></a>`fbx-binary` | FBX — Binary scene revisions | .fbx | R □ · V □ · W □ | B | Managed implementation requires independently sourced file details; no native SDK dependency implied. [fbx](sources.md#fbx) | — |
| <a id="fbx-ascii"></a>`fbx-ascii` | FBX — ASCII scene revisions | .fbx | R □ · V □ · W □ | B | [fbx](sources.md#fbx) | — |
| <a id="usd-ascii"></a>`usd-ascii` | USD — USDA text layers | .usda .usd | R □ · V □ · W □ | B | Layer parsing, composition and rendered scene features are separate acceptance scopes. [usd](sources.md#usd) | — |
| <a id="usd-crate"></a>`usd-crate` | USD — USDC crate layers | .usdc .usd | R □ · V □ · W □ | B | [usd](sources.md#usd) | — |
| <a id="usdz"></a>`usdz` | USDZ — Packaged scene/resources | .usdz | R □ · V □ · W □ | B | [usd](sources.md#usd) | — |
| <a id="usd-composition"></a>`usd-composition` | USD — References, variants, payloads and instancing | .usd .usda .usdc | R □ · V □ · W □ | B | [usd](sources.md#usd) | — |
| <a id="vrml1"></a>`vrml1` | VRML — Version 1 | .wrl .vrml | R □ · V □ · W □ | C | [x3d](sources.md#x3d) | — |
| <a id="vrml2"></a>`vrml2` | VRML — VRML97 / version 2 | .wrl .vrml | R □ · V □ · W □ | C | [x3d](sources.md#x3d) | — |
| <a id="x3d-xml"></a>`x3d-xml` | X3D — XML scene encoding | .x3d | R □ · V □ · W □ | C | [x3d](sources.md#x3d) | — |
| <a id="x3d-classic"></a>`x3d-classic` | X3D — Classic VRML encoding | .x3dv | R □ · V □ · W □ | C | [x3d](sources.md#x3d) | — |
| <a id="x3d-binary"></a>`x3d-binary` | X3D — Compressed binary encoding | .x3db | R □ · V □ · W □ | C | [x3d](sources.md#x3d) | — |
| <a id="blend"></a>`blend` | Blender — Versioned .blend data blocks | .blend | R □ · V □ · W □ | C | Import/render/export scope is separate from supporting every application node or modifier. [blend](sources.md#blend) | — |
| <a id="alembic-ogawa"></a>`alembic-ogawa` | Alembic — Ogawa geometry cache | .abc | R □ · V □ · W □ | B | [alembic](sources.md#alembic) | — |
| <a id="alembic-hdf5"></a>`alembic-hdf5` | Alembic — Legacy HDF5 geometry cache | .abc | R □ · V □ · W □ | C | [alembic](sources.md#alembic) | — |

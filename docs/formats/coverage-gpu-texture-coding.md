# GPU texture coding

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#gpu-texture-coding)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="bc1"></a>`bc1` | BC1 / DXT1 — RGB / one-bit alpha blocks | .dds .ktx .ktx2 | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="bc2"></a>`bc2` | BC2 / DXT3 — Explicit alpha blocks | .dds .ktx .ktx2 | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="bc3"></a>`bc3` | BC3 / DXT5 — Interpolated alpha blocks | .dds .ktx .ktx2 | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="bc4"></a>`bc4` | BC4 — One-component signed/unsigned blocks | .dds .ktx .ktx2 | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="bc5"></a>`bc5` | BC5 — Two-component signed/unsigned blocks | .dds .ktx .ktx2 | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="bc6h"></a>`bc6h` | BC6H — HDR RGB blocks | .dds .ktx .ktx2 | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="bc7"></a>`bc7` | BC7 — RGBA block coding | .dds .ktx .ktx2 | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="etc1"></a>`etc1` | ETC1 — RGB blocks | .pkm .ktx | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="etc2-eac"></a>`etc2-eac` | ETC2 / EAC — RGB/RGBA and one-/two-channel blocks | .ktx .ktx2 | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="astc-ldr"></a>`astc-ldr` | ASTC — LDR block coding | .astc .ktx .ktx2 | D □ · E □ | B | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="astc-hdr"></a>`astc-hdr` | ASTC — HDR block coding | .astc .ktx .ktx2 | D □ · E □ | C | [gpu-textures](sources.md#gpu-textures) | — |
| <a id="pvrtc"></a>`pvrtc` | PVRTC — PVRTC1 / PVRTC2 | .pvr .ktx | D □ · E □ | C | [gpu-textures](sources.md#gpu-textures), [discovery](sources.md#discovery) | — |
| <a id="basis-etc1s"></a>`basis-etc1s` | Basis Universal — ETC1S / BasisLZ | .basis .ktx2 | D □ · E □ | B | Decode/transcode and container supercompression are distinct boundaries. [ktx](sources.md#ktx), [gltf](sources.md#gltf) | — |
| <a id="basis-uastc"></a>`basis-uastc` | Basis Universal — UASTC | .basis .ktx2 | D □ · E □ | B | [ktx](sources.md#ktx), [gltf](sources.md#gltf) | — |

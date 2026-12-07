# Point clouds, geometry compression and volumes

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#point-clouds-geometry-compression-and-volumes)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="las12"></a>`las12` | LAS — 1.2 point records | .las | R □ · V □ · W □ | B | [points](sources.md#points) | — |
| <a id="las14"></a>`las14` | LAS — 1.4 point records and extended metadata | .las | R □ · V □ · W □ | B | [points](sources.md#points) | — |
| <a id="laz"></a>`laz` | LAZ — Lossless compressed LAS | .laz | R □ · V □ · W □ | B | Compressed point reconstruction and spatial preview are separate acceptance stages. [points](sources.md#points) | — |
| <a id="e57"></a>`e57` | E57 — 3D imaging/point exchange | .e57 | R □ · V □ · W □ | C | [points](sources.md#points) | — |
| <a id="pcd-ascii"></a>`pcd-ascii` | PCD — ASCII point-cloud fields | .pcd | R □ · V □ · W □ | B | [points](sources.md#points) | — |
| <a id="pcd-binary"></a>`pcd-binary` | PCD — Binary / binary-compressed fields | .pcd | R □ · V □ · W □ | B | [points](sources.md#points) | — |
| <a id="xyz-points"></a>`xyz-points` | XYZ / PTS / PTX — Text point-cloud families | .xyz .pts .ptx | R □ · V □ · W □ | C | Specify delimiters, attributes, units and coordinate conventions; split dialects as selected. [points](sources.md#points), [discovery](sources.md#discovery) | — |
| <a id="draco-mesh"></a>`draco-mesh` | Draco — Compressed triangular meshes | .drc | D □ · E □ | B | [geometry-codecs](sources.md#geometry-codecs), [gltf](sources.md#gltf) | — |
| <a id="draco-points"></a>`draco-points` | Draco — Compressed point clouds | .drc | D □ · E □ | B | [geometry-codecs](sources.md#geometry-codecs) | — |
| <a id="meshopt"></a>`meshopt` | Meshopt — Vertex/index/attribute compression | — | D □ · E □ | B | glTF buffer-view compression is separate from scene parsing and rendering. [geometry-codecs](sources.md#geometry-codecs), [gltf](sources.md#gltf) | — |
| <a id="gaussian-ply"></a>`gaussian-ply` | Gaussian splats — PLY-based scene conventions | .ply | R □ · V □ · W □ | C | Pin attribute schema, spherical harmonics, opacity and ordering; no universal PLY splat standard implied. [geometry-codecs](sources.md#geometry-codecs), [obj-ply](sources.md#obj-ply) | — |
| <a id="spz"></a>`spz` | SPZ — Compressed Gaussian splats | .spz | D □ · E □ | C | [geometry-codecs](sources.md#geometry-codecs) | — |
| <a id="openvdb"></a>`openvdb` | OpenVDB — Sparse volume grids | .vdb | R □ · V □ · W □ | C | [volumes](sources.md#volumes) | — |
| <a id="nanovdb"></a>`nanovdb` | NanoVDB — Compact sparse volume grids | .nvdb | R □ · V □ · W □ | C | [volumes](sources.md#volumes) | — |
| <a id="dicom-images"></a>`dicom-images` | DICOM — Image transfer syntaxes / multiframe objects | .dcm .dicom | R ◐ · V ◐ · W □ | C | Opening monochrome frame from native little-endian Part 10 images with basic modality and display transforms. [volumes](sources.md#volumes) | — |
| <a id="nifti1"></a>`nifti1` | NIfTI — NIfTI-1 volumes | .nii .nii.gz .hdr .img | R □ · V □ · W □ | C | [volumes](sources.md#volumes) | — |
| <a id="nifti2"></a>`nifti2` | NIfTI — NIfTI-2 volumes | .nii .nii.gz | R □ · V □ · W □ | C | [volumes](sources.md#volumes), [discovery](sources.md#discovery) | — |

# AV1 High, Professional and scalable decoding performance

[Performance index](README.md) · [Measurement contract](methodology.md) ·
[AV1 Main and elementary streams](video-av1.md) · [AV1 reports](reports-av1.md)

<!-- comparisons:start -->

| Case | Operation / representative workload | Implementation | Track | Compared with | CPU model | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |
| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| <a id="av1-decode-high"></a>`av1-decode-high` | decode: Argon AV1 High 4:4:4 sequence to native frame hashes | Planned | ordinary | FFmpeg / libdav1d | — | — | — | — | — | [Related measurements](results/2026-12-06-video-corpus/README.md); target run open |
| <a id="av1-decode-professional"></a>`av1-decode-professional` | decode: Argon AV1 Professional high-bit-depth sequence to native frame hashes | Planned | ordinary | FFmpeg / libdav1d | — | — | — | — | — | [Related measurements](results/2026-12-06-video-corpus/README.md); target run open |
| <a id="av1-decode-argon-nonbase-point"></a>`av1-decode-argon-nonbase-point` | decode: Complete Argon Main AV1 OBU with the first operating point excluding the base layer | Partial | ordinary | AOMedia aomdec 3.8.2 | Intel Core i5-12450H | 3 ms / 3 ms / 8 MB | 6 ms / 6 ms / 14 MB | +89.2% | +104.9% | [Measurements](results/2026-12-06-av1-scalability/README.md) · 2 native pictures and all 1,248 YUV bytes match. No container timestamps |
| <a id="av1-decode-argon-two-spatial-layers"></a>`av1-decode-argon-two-spatial-layers` | decode: Complete Argon Main AV1 OBU with two spatial layers and decoder model timing | Partial | ordinary | AOMedia aomdec 3.8.2 | Intel Core i5-12450H | 300 ms / 300 ms / 146 MB | 1,031 ms / 1,028 ms / 45 MB | +242.3% | +243.5% | [Measurements](results/2026-12-06-av1-scalability/README.md) · 11 native pictures and all 23,450,826 YUV bytes match. No container timestamps |
| <a id="av1-decode-argon-nonadjacent-spatial-layers"></a>`av1-decode-argon-nonadjacent-spatial-layers` | decode: Complete Argon Main AV1 OBU selecting nonadjacent spatial layers | Partial | ordinary | AOMedia aomdec 3.8.2 | Intel Core i5-12450H | 522 ms / 522 ms / 197 MB | 2,049 ms / 2,046 ms / 66 MB | +291.8% | +292.7% | [Measurements](results/2026-12-06-av1-scalability/README.md) · 5 native pictures and all 33,810,008 YUV bytes match. No container timestamps |
| <a id="av1-decode-argon-base-point"></a>`av1-decode-argon-base-point` | decode: Complete Argon Main AV1 OBU selecting only its base-layer operating point | Partial | ordinary | AOMedia aomdec 3.8.2 | Intel Core i5-12450H | 32 ms / 32 ms / 45 MB | 53 ms / 50 ms / 28 MB | +55.3% | +63.9% | [Measurements](results/2026-12-06-av1-scalability/README.md) · 1 native pictures and all 2,243,780 YUV bytes match. No container timestamps |

<!-- comparisons:end -->

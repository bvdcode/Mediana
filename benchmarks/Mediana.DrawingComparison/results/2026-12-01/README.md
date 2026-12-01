# Drawing performance and quality · December 1, 2026

Mediana `9e51f1fb` · Intel Core i5-12450H · Ubuntu 24.04.5 LTS x64,
Linux 6.8.0-149 · 39 GiB RAM · .NET 11.0.0 Release JIT, SDK 11.0.100.
The reference is ImageSharp 4.1.3, ImageSharp.Drawing 3.1.3 and Fonts 3.2.0.

Both tools use the exact four November font files and the same geometry, font
sizes, and canvas. The [November report](../2026-11-06/README.md) contains the font
hashes, reference quality rule and reproduction commands. Font, vector and large
canvas benchmarks use logical CPUs `8,10`, three fresh processes per engine
and one rendering context. Sustained runs use logical CPUs `8,9,10,11` and
one 30-second run per engine with each of 1, 2 and 4 contexts. These are efficiency
cores. Tiered compilation is disabled in both tools.

| Suite | Workloads | Elapsed ≤ reference × 1.05 | Allocation ≤ reference × 1.05 | Peak RSS ≤ reference × 1.05 |
| --- | ---: | ---: | ---: | ---: |
| Text and tables | 60 | 60 | 60 | 60 |
| Vectors | 36 | 18 | 16 | 28 |
| 30-second series | 12 | 9 | 9 | 9 |
| 10,240 × 10,240 canvases | 3 | 3 | 2 | 3 |

The edge RMSE check passes for **84/84** scenes
(60/60 font and table scenes, 24/24 vector scenes).
Concurrent processes verify the complete RGBA output of each additional
per-context check against the corresponding single-context rendering.

[All CPU, elapsed time, RSS, allocation and percentage comparisons](summary.csv) ·
[Per-process ranges and cold timings](summary.json) · [Host and runtime metadata](metadata.json)

Raw measurements for [text and tables](fonts.jsonl), [vectors](vectors.jsonl),
[30-second series](series.jsonl) and [large canvases](large.jsonl).
Output checks for [text and tables](quality-fonts.jsonl) and [vectors](quality-vectors.jsonl).

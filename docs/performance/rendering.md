# Document and graphics performance

[Performance index](README.md) · [Measurement contract](README.md#measurement-contract)

<!-- comparisons:start -->

| Case | Operation / representative workload | Implementation | Track | Compared with | CPU model | Reference CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS | Elapsed Δ | CPU Δ | Evidence |
| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| <a id="pdf-page"></a>`pdf-page` | render: Letter page with Core14 text and 540 vector rectangles at 96 DPI | Partial | ordinary | Poppler 26.05.0 | Intel Core i5-12450H | 52 ms / 53 ms / 16 MB | 92 ms / 79 ms / 112 MB | +51.0% | +75.8% | [Measurements](results/2026-12-01-refresh/README.md) · 816×1056 RGBA8 RMSE 12.936, max error 255 |
| <a id="word-page"></a>`word-page` | render: First Letter page; paragraphs/table/photo/footer using installed DejaVu Sans at 96 DPI | Partial | ordinary | LibreOfficeDev 26.8 alpha0 | Intel Core i5-12450H | 424 ms / 489 ms / 241 MB | 265 ms / 266 ms / 124 MB | -45.5% | -37.5% | [Measurements](results/2026-12-01-refresh/README.md) · 816×1056 RGBA8 RMSE 43.807, max error 255 |
| <a id="presentation-slide"></a>`presentation-slide` | render: 960x540 slide; inherited title layout plus photo and themed chart shapes | Partial | ordinary | LibreOfficeDev 26.8 alpha0 | Intel Core i5-12450H | 538 ms / 605 ms / 204 MB | 303 ms / 303 ms / 122 MB | -50.0% | -43.7% | [Measurements](results/2026-12-01-refresh/README.md) · 960×540 RGBA8 RMSE 13.824, max error 255 |
| <a id="spreadsheet-read"></a>`spreadsheet-read` | read: All 400000 numeric XLSX cells including 80000 cached formulas; LE binary64 export | Partial | heavy | ExcelDataReader 3.9.0 / .NET 11 JIT | Intel Core i5-12450H | 596 ms / 622 ms / 50 MB | 364 ms / 362 ms / 21 MB | -41.8% | -38.8% | [Measurements](results/2026-12-01-refresh/README.md) · All 400,000 binary64 values match. JIT reference and Native AOT Mediana |
| <a id="mesh-preview"></a>`mesh-preview` | render: Complete 28-mesh dog.3mf model to 512-square RGBA; warmed JIT operation mean and lifetime RSS | Partial | heavy | Render.NET `8d2a437` / .NET 11 JIT | Intel Core i5-12450H | 870 ms / 665 ms / 184 MB | 718 ms / 568 ms / 216 MB | -14.7% | -17.5% | [Measurements](results/2026-12-01-refresh/README.md) · All RGBA bytes match. Warmed JIT operation mean and process lifetime peak RSS |

<!-- comparisons:end -->

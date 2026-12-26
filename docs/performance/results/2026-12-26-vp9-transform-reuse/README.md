# VP9 transform workspace reuse

This measurement isolates a VP9 decoder optimization that reuses the column
workspace across inverse transforms instead of creating a short-lived stack
buffer for every block. The coefficient and transform buffers remain separate,
so transform writes cannot overwrite decoded coefficients.

The input is the 100-frame 1280×720 VP9 alpha WebM from the Xiph comparison
corpus. Mediana and FFmpeg 6.1.1 were run in fresh Native AOT and FFmpeg
processes with one video worker thread. Three runs were collected for the
baseline and optimized Mediana builds. The FFmpeg measurements are the matching
three runs from the same corpus comparison.

| Engine / build | CPU | Elapsed | Peak RSS | Managed allocations |
| --- | ---: | ---: | ---: | ---: |
| Mediana baseline | 4.321 s | 4.304 s | 51.0 MiB | 46.9 MiB |
| Mediana optimized | 4.297 s | 4.280 s | 50.9 MiB | 46.7 MiB |
| FFmpeg 6.1.1 | 1.955 s | 1.956 s | 71.7 MiB | not collected |

The optimized Mediana build reduced median CPU time by 0.56%, elapsed time by
0.54%, peak RSS by 0.25% and managed allocations by 0.33% relative to the
baseline. The result is a small improvement because the transform still keeps
its independent one-dimensional scratch buffer for numerical safety.

All 100 decoded frame hashes match the FFmpeg reference. The three optimized
runs produced the same complete framehash fingerprint
`4f99ab2a25225d2f7068bbf25a3f371cc6dab61e76b2c145536ce931d69c2370`.

Raw measurements are in [measurements.jsonl](measurements.jsonl). Frame
validation is in [validation.jsonl](validation.jsonl), and the input identity
is in [metadata.json](metadata.json).

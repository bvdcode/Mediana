# Performance measurement contract

[Performance index](README.md) · [Additional reports](reports.md)

## Reading the tables

Each row names the reference implementation. The result columns show **CPU time /
elapsed time / peak RSS**. CPU time includes user and system time. Peak RSS is
maximum resident process memory in decimal MB.

Elapsed Δ and CPU Δ are `100 × (Mediana − reference) / reference` using the
unrounded values. Negative values mean lower elapsed time or CPU use. Use the
report, revision and CPU affinity to group rows when aggregating measurements
from [results.csv](results.csv).

## Comparing workloads

- Compare the same input, selected streams/pages, dimensions, precision, color
  interpretation and output operation. A raw decoder result and a PNG preview
  are separate workloads. For documents fix fonts, resolution and page selection.
- Report CPU time, elapsed time and peak resident memory. Elapsed time includes
  processing and waiting. Managed allocations and peak resident memory are
  different quantities.
- Record source revision, build/runtime, reference versions, input hash, options,
  CPU topology/affinity, thread settings, output storage, repetitions and cache
  conditions. Match CPU access explicitly. The same CPU allowance does not imply
  the implementations use identical internal parallelism.
- Use at least three alternating fresh-process pairs for an initial comparison.
  Preserve individual values and report medians plus ranges. Run without other
  heavy jobs for acceptance of small performance changes. Shared-host snapshots
  describe that run, not a universal speed ratio.
- Process the whole file, every frame/sample and finalization where the case
  requires it. Short previews do not represent sustained video transcoding.
  Decode, encode, rendering, remuxing and indexing have separate operations.
- Validate all output samples outside timing. Compare lossless samples exactly;
  disclose lossy rounding and rendering differences. For encoding, record output
  size/bitrate and decoded quality alongside time. A faster low-quality encoder
  does not establish a matched-quality advantage.
- Measure CPU software paths first. Default-thread runs, fixed CPU budgets,
  hardware acceleration, startup latency and reused decoder instances are
  separate comparison series.

The [comparison runner](../../benchmarks/Mediana.MediaComparison/README.md)
preserves individual process and sample-validation records. Publish a measurement
after recording the input, full operation and output observations.

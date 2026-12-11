# Complete H.264 Baseline/CAVLC transcode with residual masks

[H.264 reports](../../reports-avc.md) ·
[Earlier sustained encodes and isolated writer comparison](../2026-12-01-sustained-avc/README.md#cavlc-residual-writing)

Both engines transcode all 43,201 pictures from the pinned 30-minute
1280×720 H.264 input to video-only MPEG-TS. The encoder targets 10 Mbit/s
with a two-second buffer and GOPs of 48 pictures. Three fresh-process
pairs alternate order on physical P cores 2 and 4 of an Intel Core
i5-12450H. Mediana `5071bfe2` uses .NET 11 Linux x64 Native AOT and
one CAVLC slice per picture. FFmpeg 6.1.1 uses libx264 `veryfast`,
Baseline and two threads. Each timed run writes and closes a regular
file on tmpfs. Independent decode and quality measurement run afterward.

## Complete transcode medians

| Encoder | Elapsed (s) | CPU (s) | Peak RSS (MiB) | MPEG-TS bytes | PSNR (dB) | SSIM |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Mediana | 531.33 | 676.57 | 55.50 | 2,319,424,996 | 47.0909 | 0.993003 |
| FFmpeg/libx264 | 248.95 | 437.74 | 138.02 | 2,276,251,360 | 48.8890 | 0.996265 |

Mediana uses 2.13× the elapsed time and 1.55×
the CPU time. Its peak RSS is 59.8% lower. Its transport is
1.90% larger and its decoded PSNR is 1.80
dB lower.

The Mediana runs and both arms of the earlier isolated writer comparison
produce the same complete transport SHA-256. The isolated writer change
reduced elapsed time by 3.9% and CPU by 5.3% in its paired observation.
The latest series establishes current repeatability and the reference gap.

## Full independent validation

Each unique transport is independently decoded to the end and compared
against every source picture. All six runs have 43,201 timed pictures
and strictly increasing DTS. Both engines start video PTS at one second.
Maximum normalized presentation-time deviations are 1/180,000 s for
Mediana and 1/800 s for FFmpeg. Identical output fingerprints reuse the
full decode comparison for the same bytes.

[Individual process measurements](measurements.jsonl) ·
[Complete quality and clocks](validation.jsonl) ·
[Input, build and command metadata](metadata.json)

## Reproduction

Prepare `video-30m.mp4` using the
[recorded source preparation](../2026-11-06-expanded/README.md#inputs-and-preparation)
and confirm the SHA-256. Build `Mediana.OperationComparison` for
`linux-x64` Release Native AOT. Use the commands and order in the
[manifest](metadata.json) with cores 2 and 4 and
`DOTNET_PROCESSOR_COUNT=2` and `DOTNET_TieredCompilation=0` for Mediana.
Measure CPU time, elapsed time and peak RSS including the transport
write. Use FFprobe to verify all video timestamps and FFmpeg to score
all decoded pictures against the source in presentation order.

# Whole-file performance · December 1, 2026

Mediana `9e51f1fb` · Intel Core i5-12450H (4 P cores, 4 E cores, 12 logical CPUs) ·
Ubuntu 24.04.5 LTS x64, Linux 6.8.0-149, glibc 2.39 · 39 GiB host RAM (32 GiB
cgroup limit) · .NET SDK 11.0.100 and runtime 11.0.0.

[Results and percentage differences](../../README.md#workloads) ·
[Individual timings](measurements.jsonl) · [Medians and ranges](ranges.csv) ·
[Output checks](validation.jsonl) ·
[Input hashes, builds and exact arguments](metadata.json)

## Measurement conditions

- Each workload uses three fresh-process pairs and alternates execution order.
  The tables show medians. CPU time is user plus system time. Elapsed time
  covers process startup, the complete operation and output finalization. Peak
  RSS is resident process memory. Both implementations use the same warm input
  cache and write outputs to tmpfs. Full output validation runs outside timing.
- The CLI and standalone Mediana media operations use Linux x64 Release Native
  AOT. Each pair uses the same two physical cores. Logical CPUs `0,6` or `2,4`
  are performance cores. The two CBR MP3 cases and mesh use efficiency cores
  `8,10`. The exact affinity and per-tool thread options are in the metadata.
  Concurrent series use separate cores on the same host.
- Mesh compares both implementations under .NET 11 Release JIT with tiering
  disabled. Each process warms up and measures three complete load-and-render
  operations. Its reported time is the mean per operation and its RSS is the
  lifetime process peak. The ExcelDataReader reference also uses .NET 11 JIT.

## Inputs and output fidelity

The two camera HEIC files and the 30-minute video match their November input
hashes. The 30-minute input repeats the original Big Buck Bunny AVC/5.1 AAC
source. The [input preparation](../2026-11-06-expanded/README.md#inputs-and-preparation)
and [source attribution](../../../real-hd.md) document the source and transforms.
The metadata identifies each replacement by SHA-256.

- The MP3 decode and resample cases use a new 2,460.096-second 48 kHz stereo
  128 kbit/s MP3 of the repeated film soundtrack. Both receive the same input.
  The input omits the Xing header so the full decoded sample counts agree.
- The regenerated 30-minute Ogg/Opus container has a different file hash. Its
  complete extracted Opus payload has the same SHA-256 as the November run.
  The lossless WebP animation was re-encoded from the TGS fixture with the
  pinned rlottie build. The two decoders match every composited RGBA frame.
- The source-color HEIC rows use nearest-neighbor chroma in both tools. The PNG
  preview uses the current Mediana default (bilinear) and `heif-convert` with
  nearest-neighbor chroma. The tools also handle ICC profiles at different
  stages. Validation compares their output in sRGB.
- The AAC 5.1 decode has 494,602 differing PCM16 samples out of 171,786,240.
  The maximum absolute error is 11,291 and the RMSE is 24.194. The table and
  output checks retain the image, document and resampling differences as well.

Prepare the MP3 from the stereo FLAC soundtrack before timing:

```sh
ffmpeg -nostdin -v error -stream_loop -1 -i soundtrack.flac -t 2460.072 \
  -ar 48000 -ac 2 -c:a libmp3lame -b:a 128k -write_xing 0 recording-long.mp3
```

The encoded MP3 contains 118,084,608 samples per channel. `long-session.mp3`
is the same file supplied to the resampling commands.

## Encoded output sizes

The sizes are medians of the complete output files. AVC sizes include MPEG-TS
container data. The source fidelity column is ordered reference / Mediana.

| Workload | Reference bytes | Mediana bytes | Source fidelity |
| --- | ---: | ---: | --- |
| 30-minute AVC/MPEG-TS transcode | 2,276,306,820 | 2,319,701,168 | 48.89 / 45.34 dB PSNR over all 43,201 frames |
| WebP lossless | 7,703,882 | 8,962,318 | Both decode to the exact source RGBA8 |
| WebP lossy | 1,101,804 | 1,505,268 | 4.753 / 4.361 RGBA8 RMSE |

## Mesh rendering vs Render.NET

Both implementations load each complete model and render a 512 × 512 preview.
Render.NET is pinned to `8d2a437`. Every pair produced identical RGBA bytes.
Each time is per operation. Peak RSS is process memory and allocation is managed
memory per operation. The two memory columns are ordered Render.NET / Mediana.

| Model | Render.NET elapsed / CPU (ms) | Mediana elapsed / CPU (ms) | CPU Δ | Peak RSS (MiB) | Allocation (MiB) |
| --- | ---: | ---: | ---: | ---: | ---: |
| `benchy.stl` | 955.7 / 1225.8 | 602.4 / 819.3 | −33.2% | 197.2 / 206.5 | 130.7 / 111.1 |
| `spot_triangulated.obj` | 455.4 / 816.8 | 310.9 / 566.0 | −30.7% | 111.9 / 110.8 | 32.1 / 30.8 |
| `spot_quadrangulated.obj` | 428.1 / 770.2 | 311.4 / 568.6 | −26.2% | 111.6 / 110.6 | 30.8 / 29.7 |
| `mug.3mf` | 653.9 / 1190.2 | 362.1 / 643.8 | −45.9% | 125.0 / 124.7 | 29.5 / 26.6 |
| `mech.3mf` | 473.6 / 617.4 | 402.3 / 537.4 | −13.0% | 149.6 / 127.9 | 83.0 / 61.1 |
| `dog.3mf` | 665.3 / 870.2 | 567.5 / 718.0 | −17.5% | 175.9 / 206.4 | 125.8 / 94.3 |

The six-model series uses E cores. The
[November report](../../../mesh-performance.md#complete-read-and-render) uses P
cores and .NET 10. The `dog.3mf` pair is in the main table and raw files above.
The other five comparisons have separate [timings](mesh-measurements.jsonl) and
[output checks](mesh-validation.jsonl).

# AV1 CDEF vector filtering

The AV1 constrained directional enhancement filter uses 128-bit integer vectors
for rows of four or eight samples in interior blocks. It applies the same sample
limits and rounding as scalar filtering. Blocks at picture edges use the existing
bounds checks.

Benchmark consumers used .NET 11 Linux x64 Native AOT on an Intel Core i5-12450H
with logical CPUs 2 and 4. The baseline code is `8f98ddee` and the optimized
code is `f9423ff4`. Each comparison contains five alternating fresh-process
pairs. Timing includes complete MP4 reads, AV1 reconstruction and native-frame
SHA-256 serialization. CDEF and precision tests cover 8-, 10- and 12-bit sample
kernels independently of the full-video comparison.

## Inputs

Foreman is the [same 300-frame 8-bit input](../2026-12-06-video-corpus/README.md)
used in the initial corpus comparison. Motion is a six-second 960 × 540 24 fps
10-bit sample. Generate it with FFmpeg 6.1.1 and libaom.

```sh
ffmpeg -nostdin -v error -f lavfi -i 'testsrc2=size=960x540:rate=24:duration=6' \
  -map 0:v:0 -an -c:v libaom-av1 -threads 2 -cpu-used 6 -lag-in-frames 0 \
  -g 48 -crf 34 -b:v 0 -pix_fmt yuv420p10le motion-av1-main10.mp4
```

| Workload | Input | SHA-256 |
| --- | --- | --- |
| `av1-decode-foreman-cdef` | `foreman-av1-main8.mp4` | `688f1812506ae84cdbfb6b970b54ba2dc848c12792d724e4d5f0ce07f599e0ed` |
| `av1-decode-motion-main10-cdef` | `motion-av1-main10.mp4` | `1e2c67dda66a589d431cf513eca340476a97fef4779dc2ae99169e77f0dd3646` |

## Mediana before and after

Each cell lists median CPU, elapsed and peak RSS. All 300 Foreman and 144 motion
frame hashes, presentation timestamps and durations matched before and after.

| Workload | Before | After | CPU Δ |
| --- | ---: | ---: | ---: |
| `av1-decode-foreman-cdef` | 5.344 s / 5.358 s / 23.9 MB | 3.345 s / 3.394 s / 24.0 MB | -37.4% |
| `av1-decode-motion-main10-cdef` | 4.512 s / 4.513 s / 44.7 MB | 3.042 s / 3.038 s / 41.5 MB | -32.6% |

## Optimized Mediana and FFmpeg

FFmpeg 6.1.1 uses libdav1d with two decoder threads and one frame output thread.
All frame hashes and timings matched in this series as well.

| Workload | FFmpeg | Mediana | Mediana / FFmpeg CPU |
| --- | ---: | ---: | ---: |
| `av1-decode-foreman-cdef` | 0.477 s / 0.315 s / 58.8 MB | 3.359 s / 3.439 s / 24.6 MB | 7.05× |
| `av1-decode-motion-main10-cdef` | 0.927 s / 0.677 s / 93.9 MB | 2.997 s / 2.994 s / 40.0 MB | 3.23× |

[Before and after measurements](before-after-measurements.jsonl) ·
[Before and after verification](before-after-validation.jsonl) ·
[Before and after metadata](before-after-metadata.json)

[FFmpeg comparison measurements](measurements.jsonl) ·
[FFmpeg comparison verification](validation.jsonl) ·
[FFmpeg comparison metadata](metadata.json)

The baseline consumer SHA-256 is `8d0cfb01d191804997c8a0ed8a459cb157ae78df676cb61d6e91e4892bc44661`.
The optimized consumer SHA-256 is `193dc6b64d5885500b64574553acda8f47ff83e6a62632ff074e82c53f81cf0d`.

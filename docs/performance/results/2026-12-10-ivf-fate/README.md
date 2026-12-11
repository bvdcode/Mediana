# Direct IVF decoding on FFmpeg FATE

[Performance index](../../README.md) · [IVF reader contract](../../../../src/Mediana.Containers.Ivf/README.md)

Mediana reads the signed presentation timestamps from the original IVF
packet headers on the file's rate and scale. Packet durations remain
unknown. The comparison checks native sample hashes and exact presentation
times for the shown pictures.

## Complete FATE inventory

The FATE snapshot contains 36 IVF inputs. Both decoders reach EOF on
every input. Native frame hashes and presentation times agree for all
1,200 decoded pictures, including the VP9 resolution-change stream and
AV1 streams with film grain, changes in picture size and scalable layers.

| Codec | Inputs | Matching frames and PTS |
| --- | ---: | ---: |
| VP8 | 18 | 853 |
| VP9 | 1 | 10 |
| AV1 | 17 | 337 |
| Total | 36 | 1,200 |

The CLI probe reports the native IVF declarations. The default PNG
conversion produces 320×240 from `av1/film_grain.ivf` and 352×288 from
`vp9-test-vectors/vp90-2-05-resize.ivf`. The latter's first decoded picture
differs from the 320×240 file-header declaration.

[FATE inventory](fate-validation.jsonl) · [Input fingerprints and commands](fate-metadata.json)

## Paired complete decode

Three alternating fresh-process pairs use logical CPUs 2 and 4 on an
Intel Core i5-12450H. Mediana uses Linux x64 .NET 11 Native AOT.
FFmpeg 6.1.1 uses two decoder threads and one rawvideo output thread,
with libdav1d for the paired AV1 workloads. Each run decodes to EOF
and writes native frame hashes. The table gives median process metrics.

| Input | Pictures | FFmpeg CPU / elapsed / peak RSS | Mediana CPU / elapsed / peak RSS |
| --- | ---: | ---: | ---: |
| FATE VP8 Comprehensive, 320×240 | 260 | 0.166 s / 0.155 s / 57.3 MB | 0.562 s / 0.549 s / 20.6 MB |
| FATE VP9 resolution change | 10 | 0.043 s / 0.043 s / 57.8 MB | 0.027 s / 0.026 s / 20.1 MB |
| FATE AV1 Main all-intra, 352×288 | 39 | 0.191 s / 0.128 s / 58.4 MB | 0.670 s / 0.676 s / 19.5 MB |
| UVG Bosphorus AV1 Main 8-bit, 1920×1080 | 120 | 1.947 s / 1.289 s / 137.9 MB | 10.232 s / 10.226 s / 68.4 MB |
| UVG Bosphorus VP9 Profile 3 12-bit 4:4:4, 960×540 | 120 | 1.609 s / 1.247 s / 100.0 MB | 2.656 s / 2.653 s / 42.1 MB |

The two Bosphorus IVF inputs use stream copy from the existing
[AV1 MP4](../2026-12-10-av1-compound-rows/README.md) and
[VP9 WebM](../2026-12-06-vp9-loop-filter/README.md) sources. The commands use
FFmpeg with `-copyts -map 0:v:0 -c:v copy -f ivf`.

[Measurements](measurements.jsonl) · [Frame checks](validation.jsonl) ·
[Input fingerprints and commands](metadata.json)

[Packet reading, timestamps and payload hashes without decoding](../2026-12-10-ivf-packets/README.md)
